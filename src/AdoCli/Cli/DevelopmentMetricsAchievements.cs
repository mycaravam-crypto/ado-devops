namespace AdoCli.Cli;

using System.Globalization;
using System.Net;
using System.Text;
using AdoCli.Api;

public static partial class DevelopmentMetrics
{
    public sealed record AchievementYear(int Year, bool Partial, int WorkItemsCreated,
        IReadOnlyDictionary<string, int> CreatedByType);

    public sealed record ObservedWorkItemType(string RawType, string NormalizedType, int Count);
    public sealed record AchievementDetection(int DirectIds, int IndirectTestCases, int UnavailableLinkedTargets,
        int UnavailableStorySources, int NonTestTargets);

    public sealed record AnnualAchievements(IReadOnlyList<AchievementYear> Years,
        IReadOnlyList<string> WorkItemTypes, int ScopedItems, int UnavailableItems, bool QueryComplete)
    {
        public bool Complete => QueryComplete && UnavailableItems == 0;
        public string Scope { get; init; } = "Current Area Path and descendants; all visible work item types and states";
        public string DateField => "System.CreatedDate (UTC)";
        public IReadOnlyList<ObservedWorkItemType> ObservedTypes { get; init; } = [];
        public AchievementDetection? Detection { get; init; }
    }

    private static readonly string[] StandardAchievementTypes =
        ["User Story", "Test Case", "Bug", "Task", "Feature", "Epic"];
    private const int AchievementQueryPageSize = 20000;

    /// <summary>Count each visible, currently scoped work item once by UTC creation year and current type.
    /// The optional classifier normalizes localized names while preserving original type counts; the PR month window does not apply.</summary>
    public static AnnualAchievements AggregateYearlyAchievements(DateTimeOffset generatedAt,
        IEnumerable<int> scopedIds, IEnumerable<WorkItem> items, bool queryComplete = true,
        WorkItemTypeClassifier? classifier = null)
    {
        var ids = scopedIds.ToHashSet();
        var utc = generatedAt.ToUniversalTime();
        classifier ??= new();
        var observed = new List<(int Year, string Type, string RawType)>();
        foreach (var item in items.Where(i => ids.Contains(i.Id)).DistinctBy(i => i.Id))
        {
            var rawType = item.Field("System.WorkItemType").Trim();
            var type = classifier.Normalize(rawType);
            if (type.Length == 0 || !DateTimeOffset.TryParse(item.Field("System.CreatedDate"),
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var created) ||
                created > utc)
                continue;
            observed.Add((created.UtcDateTime.Year, type, rawType));
        }

        // Stable labels and columns across years, including custom process types and empty years.
        var types = StandardAchievementTypes.Concat(observed.Select(x => x.Type)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ThenBy(t => t, StringComparer.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var byYear = observed.ToLookup(x => x.Year);
        var firstYear = observed.Count == 0 ? utc.Year : observed.Min(x => x.Year);
        var rows = new List<AchievementYear>();
        for (var year = firstYear; year <= utc.Year; year++)
        {
            var counts = types.ToDictionary(t => t, _ => 0, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in byYear[year])
                counts[entry.Type]++;
            rows.Add(new(year, year == utc.Year, counts.Values.Sum(), counts));
        }
        return new(rows, types, ids.Count, ids.Count - observed.Count, queryComplete)
        {
            ObservedTypes = observed.GroupBy(x => (x.RawType, x.Type))
                .OrderBy(g => g.Key.RawType, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ObservedWorkItemType(g.Key.RawType, g.Key.Type, g.Count())).ToArray()
        };
    }

    /// <summary>Read current area membership with ID keyset pagination (WIQL has a 20,000-item limit)
    /// and fetch only the fields needed for annual creation counts, using an optional shared type classifier.</summary>
    public static async Task<AnnualAchievements> CollectYearlyAchievementsAsync(AdoClient client,
        string project, string area, DateTimeOffset generatedAt, Action<string, int, int>? stageProgress = null,
        WorkItemTypeClassifier? classifier = null)
    {
        var (ids, items, complete) = await CollectAreaAchievementItemsAsync(client, project, area, stageProgress);
        return AggregateYearlyAchievements(generatedAt, ids, items, complete, classifier)
            with { Detection = new(ids.Count, 0, 0, 0, 0) };
    }

    /// <summary>Discover current area membership with stable ID pagination and retrieve annual reporting fields in bounded batches.</summary>
    private static async Task<(HashSet<int> Ids, List<WorkItem> Items, bool Complete)> CollectAreaAchievementItemsAsync(
        AdoClient client, string project, string area, Action<string, int, int>? stageProgress)
    {
        var ids = new HashSet<int>();
        var lastId = 0;
        var queryComplete = true;
        while (true)
        {
            List<int> page;
            try
            {
                page = await client.QueryWorkItemIdsAsync(project, new WorkItemFilter
                {
                    Everyone = true, States = ["any"], Area = NormalizeAreaPath(area), OrderById = true,
                    Wiql = "[System.Id] > " + lastId.ToString(CultureInfo.InvariantCulture)
                }, AchievementQueryPageSize);
            }
            catch (AdoException) { queryComplete = false; break; }
            // Avoid an infinite loop or incorrectly claiming completeness if the server ignores the cursor.
            if (page.Any(id => id <= lastId)) { queryComplete = false; break; }
            ids.UnionWith(page);
            if (page.Count < AchievementQueryPageSize) break;
            lastId = page.Max();
        }

        var items = new List<WorkItem>();
        var checkedItems = 0;
        const string stage = "Annual work items";
        stageProgress?.Invoke(stage, 0, ids.Count);
        foreach (var chunk in ids.Order().Chunk(200))
        {
            try
            {
                items.AddRange(await client.GetWorkItemsAsync(chunk, ["System.CreatedDate", "System.WorkItemType"]));
            }
            catch (AdoException) { /* Missing IDs are counted by the aggregator; keep other batches. */ }
            stageProgress?.Invoke(stage, checkedItems += chunk.Length, ids.Count);
        }
        return (ids, items.Where(item => ids.Contains(item.Id)).DistinctBy(item => item.Id).ToList(), queryComplete);
    }

    public static string YearlyAchievementsHtml(AnnualAchievements achievements)
    {
        var repository = achievements.Scope == RepositoryAchievementScope;
        var sb = new StringBuilder("<h2>Yearly achievements</h2><p class=\"muted\">Work items created per UTC calendar year, across all available history independently of the PR month filter. ");
        sb.Append(repository
            ? "Counts use unique work items directly linked to any available repository PR, plus verified test cases linked from those user stories. Each item uses its own creation date and normalized current type. Other unlinked work items cannot be attributed here. "
            : "Counts use current Area Path membership and normalized current work item type, including all states. Test cases outside the area are excluded here, even if linked from an in-area story. ");
        sb.Append("Deleted or inaccessible work items may not be visible. Creation counts are not delivery or test execution counts.</p>");
        if (!achievements.Complete)
            sb.Append("<p class=\"insight\"><strong>Incomplete data: observed counts are lower bounds.</strong> ")
                .Append(achievements.QueryComplete ? "" : repository ? "Some repository PR or story link sources were unavailable. " : "The area query did not complete. ")
                .Append(achievements.UnavailableItems).Append(" of ").Append(achievements.ScopedItems)
                .Append(" discovered work items could not be counted (unavailable, invalid date or missing type).</p>");
        if (achievements.Detection is { } detection)
            sb.Append("<p class=\"muted\">Detection: ").Append(detection.DirectIds).Append(" directly scoped IDs · ")
                .Append(detection.IndirectTestCases).Append(" additional verified test cases · ")
                .Append(detection.UnavailableLinkedTargets).Append(" unresolved test-link targets · ")
                .Append(detection.UnavailableStorySources).Append(" unavailable stories · ")
                .Append(detection.NonTestTargets).Append(" non-test targets excluded.</p>");
        sb.Append(YearlyAchievementChart(achievements));
        sb.Append("<div class=\"scroll\"><table id=\"achievement-table\" aria-label=\"Yearly work item creation\"><thead><tr><th scope=\"col\">Year (UTC)</th><th scope=\"col\">Work items created (total)</th>");
        foreach (var type in achievements.WorkItemTypes)
            sb.Append("<th scope=\"col\">").Append(WebUtility.HtmlEncode(type)).Append("</th>");
        sb.Append("</tr></thead><tbody>");
        foreach (var row in achievements.Years)
        {
            sb.Append("<tr data-year=\"").Append(row.Year).Append("\"><th scope=\"row\">").Append(row.Year).Append(row.Partial ? " (YTD)" : "")
                .Append("</th><td><strong>").Append(row.WorkItemsCreated).Append("</strong></td>");
            foreach (var type in achievements.WorkItemTypes)
                sb.Append("<td>").Append(row.CreatedByType.GetValueOrDefault(type)).Append("</td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table></div><p class=\"muted\">YTD = year to date at report generation. Type columns are a breakdown of the total, not additional work items.</p>");
        if (achievements.ObservedTypes.Count > 0)
        {
            sb.Append("<details class=\"achievement-diagnostics\"><summary>Work item type detection (original → normalized)</summary><div class=\"scroll\"><table><thead><tr><th>Original type</th><th>Normalized type</th><th>Counted items</th></tr></thead><tbody>");
            foreach (var type in achievements.ObservedTypes)
                sb.Append("<tr><td>").Append(WebUtility.HtmlEncode(type.RawType)).Append("</td><td>")
                    .Append(WebUtility.HtmlEncode(type.NormalizedType)).Append("</td><td>").Append(type.Count).Append("</td></tr>");
            sb.Append("</tbody></table></div></details>");
        }
        sb.Append(YearlyAchievementChartScript);
        return sb.ToString();
    }
}
