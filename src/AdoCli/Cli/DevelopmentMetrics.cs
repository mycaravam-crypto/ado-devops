namespace AdoCli.Cli;

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using AdoCli.Api;

/// <summary>Area- or repository-scoped development metrics, with explicit work item attribution.</summary>
public static partial class DevelopmentMetrics
{
    /// <summary>One UTC calendar month; <see cref="Partial"/> marks the month that contains the report time.</summary>
    public sealed record Month(string Period, int Opened, int Closed, double? AverageDays, double? MedianDays = null,
        bool Partial = false);
    public sealed record TestMetrics(int UserStories, int UserStoriesWithoutTests, int LinkedUserStories,
        int TestCases, int TestPlans, int UnassignedTestCases,
        int? StoriesWithAcceptanceCriteria = null, int? StoriesWithoutAcceptanceCriteria = null,
        int? StoriesWithoutAcceptanceCriteriaAndTests = null,
        IReadOnlyList<StoryGap>? StoriesMissingAcceptanceCriteriaAndTests = null,
        IReadOnlyList<StoryReadiness>? StoryInventory = null);
    /// <summary>A user story with neither acceptance criteria nor explicit test case links.</summary>
    public sealed record StoryGap(int Id, string Title, string? Url = null);
    /// <summary>Stories listed in the HTML gap list; JSON keeps all of them.</summary>
    public const int StoryGapDisplayLimit = 50;
    public sealed record PrDetail(int PrId, string Title, string CreatedBy, string SourceBranch, string TargetBranch, int? Commits, string ApprovedBy = "", string ClosedBy = "")
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public string OpenedMonth { get; init; } = "";
        [System.Text.Json.Serialization.JsonIgnore]
        public string ClosedMonth { get; init; } = "";
        [System.Text.Json.Serialization.JsonIgnore]
        public bool HasValidDuration { get; init; }
        /// <summary>Closure minus creation, or time open so far at report generation for PRs still open.</summary>
        public double? DaysOpen { get; init; }
        [System.Text.Json.Serialization.JsonIgnore]
        public bool StillOpen { get; init; }
    }
    public sealed record Report(string Format, string Project, string Area, DateTimeOffset GeneratedAt,
        int Months, int MatchedPullRequests, int UnlinkedPullRequests, int Opened, int Closed,
        double? AverageDays, IReadOnlyList<Month> Timeline,
        int Merged = 0, int Abandoned = 0, int OpenAtEnd = 0, double? MedianDays = null,
        int Commits = 0, double? AverageCommitsPerPr = null, int CommitCountUnavailable = 0,
        IReadOnlyList<PrDetail>? PullRequests = null, TestMetrics? Tests = null)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public AnnualAchievements? YearlyAchievements { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public RepositoryWorkItemScope? RepositoryWorkItems { get; init; }
    }

    public static Report Aggregate(string project, string area, int months, DateTimeOffset generatedAt,
        IEnumerable<PullRequest> matched, int unlinked)
    {
        // Month buckets are UTC (as are the per-PR month keys used by the HTML month filter).
        var utc = generatedAt.ToUniversalTime();
        var start = new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1 - months);
        var end = start.AddMonths(months);
        var prs = matched.ToList();
        var rows = new List<Month>();
        for (var month = start; month < end; month = month.AddMonths(1))
        {
            var next = month.AddMonths(1);
            var opened = prs.Count(p => p.CreationDate is { } date && date >= month && date < next);
            var closed = prs.Where(p => p.ClosedDate is { } date && date >= month && date < next).ToList();
            rows.Add(new Month(month.ToString("yyyy-MM", CultureInfo.InvariantCulture), opened, closed.Count,
                AverageDays(closed), MedianDays(closed), utc >= month && utc < next));
        }
        var observedClosed = prs.Where(p => p.ClosedDate is { } date && date >= start && date < end).ToList();
        return new("ado.development-metrics/v1", project, area, generatedAt, months, prs.Count, unlinked,
            rows.Sum(r => r.Opened), rows.Sum(r => r.Closed), AverageDays(observedClosed), rows,
            observedClosed.Count(p => p.Status.Equals("completed", StringComparison.OrdinalIgnoreCase)),
            observedClosed.Count(p => p.Status.Equals("abandoned", StringComparison.OrdinalIgnoreCase)),
            prs.Count(p => p.CreationDate is { } created && created < end &&
                (p.ClosedDate is null || p.ClosedDate >= end)), MedianDays(observedClosed));
    }

    /// <summary>Tested-By links count even when a test case belongs to another Area Path.</summary>
    public static HashSet<int> LinkedTestCaseIds(WorkItem story) =>
        (story.Relations ?? []).Where(TestPlanCoverage.IsTestLink)
            .Select(r => TestPlanCoverage.LinkedId(r.Url)).OfType<int>().ToHashSet();

    /// <summary>Checks for visible acceptance criteria text or embedded images, not semantic quality.</summary>
    public static bool HasAcceptanceCriteria(WorkItem story)
    {
        var html = story.Field("Microsoft.VSTS.Common.AcceptanceCriteria");
        // Remove non-visible markup before decoding entities so escaped examples remain text.
        var visible = HiddenMarkup.Replace(html, "");
        if (ImageSources.Matches(visible).Any(image =>
                !string.IsNullOrWhiteSpace(WebUtility.HtmlDecode(image.Groups["source"].Value))))
            return true;
        visible = WebUtility.HtmlDecode(Tags.Replace(visible, ""));
        return visible.Any(c => !char.IsWhiteSpace(c) &&
            char.GetUnicodeCategory(c) != UnicodeCategory.Format);
    }

    // Built once: the check runs for every user story in the area.
    static readonly System.Text.RegularExpressions.Regex HiddenMarkup = new(
        @"<!--[\s\S]*?-->|<(script|style)\b[^>]*>[\s\S]*?</\1\s*>",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly System.Text.RegularExpressions.Regex ImageSources = new(
        @"<img\b[^>]*\s+src\s*=\s*(?:""(?<source>[^""]*)""|'(?<source>[^']*)'|(?<source>[^\s>""']+))",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly System.Text.RegularExpressions.Regex Tags = new(@"<[^>]*>",
        System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Area test inventory using the same normalized discovery as annual counts.</summary>
    public static async Task<TestMetrics?> CollectTestMetricsAsync(AdoClient client, string project, string area,
        Action<string>? progress = null, Action<string, int, int>? stageProgress = null)
    {
        var classifier = new WorkItemTypeClassifier(await TryFetchAsync(() => client.GetWorkItemTypesAsync(project)));
        var (ids, items, complete) = await CollectAreaAchievementItemsAsync(client, project, area, stageProgress);
        if (!complete || items.Count != ids.Count || items.Any(item => classifier.TypeOf(item).Length == 0)) return null;
        var storyIds = items.Where(item => classifier.TypeOf(item) == "User Story").Select(item => item.Id).Order().ToArray();
        var cases = items.Where(item => classifier.TypeOf(item) == "Test Case").Select(item => item.Id).ToHashSet();
        var links = await CollectStoryTestLinksAsync(client, storyIds, items, classifier, stageProgress);
        return links.Complete ? await CollectScopedTestMetricsAsync(client, project, links, cases, "area", progress, stageProgress) : null;
    }

    /// <summary>Calculate current story readiness and project test plan assignment using verified test links and directly scoped test cases.</summary>
    private static async Task<TestMetrics> CollectScopedTestMetricsAsync(AdoClient client, string project,
        StoryTestLinks links, IReadOnlyCollection<int> directCaseIds, string scopeLabel,
        Action<string>? progress, Action<string, int, int>? stageProgress)
    {
        var storyIds = links.Stories;
        var linkedCaseIds = new HashSet<int>();
        var uncovered = 0;
        var missingCriteria = 0;
        var missingBoth = new List<StoryGap>();
        var storyInventory = new List<StoryReadiness>();
        foreach (var story in storyIds)
        {
            var linked = links.CasesFor(story);
            var readiness = DescribeStory(story, linked, client.Server, project);
            storyInventory.Add(readiness);
            if (linked.Count == 0) uncovered++;
            if (!readiness.HasCriteria)
            {
                missingCriteria++;
                if (linked.Count == 0) missingBoth.Add(new(story.Id, story.Field("System.Title"), readiness.Url));
            }
            linkedCaseIds.UnionWith(linked);
        }
        var testIds = directCaseIds.Union(linkedCaseIds).ToHashSet();
        progress?.Invoke($"Found {storyIds.Count} user stories, {directCaseIds.Count} test cases directly in {scopeLabel} scope, " +
            $"{linkedCaseIds.Count} test cases linked from stories (including other areas), " +
            $"{uncovered} stories without Tested By links, {missingCriteria} without acceptance criteria " +
            $"({missingBoth.Count} missing both).");
        var plans = testIds.Count == 0 && scopeLabel == "repository" ? new List<TestPlan>() : await client.GetTestPlansAsync(project);
        var matchingPlans = 0;
        var assignedCases = new HashSet<int>();
        var plansChecked = 0;
        stageProgress?.Invoke("Test plans", 0, plans.Count);
        foreach (var plan in plans)
        {
            var hasCases = false;
            foreach (var suite in await client.GetTestSuitesAsync(project, plan.Id))
            {
                var ids = await client.GetSuiteTestCaseIdsAsync(project, plan.Id, suite.Id);
                foreach (var id in ids)
                    if (testIds.Contains(id))
                    {
                        assignedCases.Add(id);
                        hasCases = true;
                    }
            }
            if (hasCases) matchingPlans++;
            stageProgress?.Invoke("Test plans", ++plansChecked, plans.Count);
        }
        progress?.Invoke($"Checked {plans.Count} plans; {matchingPlans} include test cases from the {scopeLabel} scope.");
        return new(storyIds.Count, uncovered, storyIds.Count - uncovered,
            testIds.Count, matchingPlans, testIds.Count - assignedCases.Count,
            storyIds.Count - missingCriteria, missingCriteria, missingBoth.Count, missingBoth, storyInventory.OrderBy(story => story.Id).ToArray());
    }

    /// <summary>Attach PR inventory and total commit count; unavailable counts are excluded from the average.</summary>
    public static Report WithPullRequests(Report report, IReadOnlyList<PrDetail> details)
    {
        var available = details.Where(p => p.Commits.HasValue).ToList();
        var total = available.Sum(p => p.Commits!.Value);
        return report with
        {
            PullRequests = details,
            Commits = total,
            AverageCommitsPerPr = available.Count == 0 ? null :
                Math.Round((double)total / available.Count, 1),
            CommitCountUnavailable = details.Count - available.Count
        };
    }

    /// <summary>Per-PR inventory row; <paramref name="asOf"/> (report time) gives the age of PRs that are still open.</summary>
    public static PrDetail Detail(PullRequest pr, int? commits, DateTimeOffset? asOf = null) =>
        new(pr.PullRequestId, pr.Title, pr.CreatedBy.DisplayName, pr.SourceRefName, pr.TargetRefName, commits,
            string.Join(", ", (pr.Reviewers ?? []).Where(r => r.Vote is 10 or 5)
                .Select(r => r.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase)),
            pr.ClosedBy?.DisplayName ?? "")
        {
            OpenedMonth = pr.CreationDate?.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture) ?? "",
            ClosedMonth = pr.ClosedDate?.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture) ?? "",
            HasValidDuration = pr.CreationDate is { } created && pr.ClosedDate is { } closed && closed >= created,
            DaysOpen = DaysOpen(pr, asOf),
            StillOpen = pr.ClosedDate is null && DaysOpen(pr, asOf).HasValue
        };

    static double? DaysOpen(PullRequest pr, DateTimeOffset? asOf) =>
        pr.CreationDate is not { } created ? null
        : pr.ClosedDate is { } closed ? (closed >= created ? Math.Round((closed - created).TotalDays, 1) : null)
        : asOf is { } now && now >= created ? Math.Round((now - created).TotalDays, 1) : null;

    public static double? AverageDays(IEnumerable<PullRequest> prs)
    {
        var durations = prs.Where(p => p.CreationDate.HasValue && p.ClosedDate.HasValue &&
                p.ClosedDate.Value >= p.CreationDate.Value)
            .Select(p => (p.ClosedDate!.Value - p.CreationDate!.Value).TotalDays).ToArray();
        return durations.Length == 0 ? null : Math.Round(durations.Average(), 1);
    }

    /// <summary>Median elapsed days for closed PRs with valid dates.</summary>
    public static double? MedianDays(IEnumerable<PullRequest> prs)
    {
        var values = prs.Where(p => p.CreationDate.HasValue && p.ClosedDate.HasValue &&
                p.ClosedDate.Value >= p.CreationDate.Value)
            .Select(p => (p.ClosedDate!.Value - p.CreationDate!.Value).TotalDays)
            .Order().ToArray();
        if (values.Length == 0) return null;
        var median = values.Length % 2 == 1 ? values[values.Length / 2] :
            (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2;
        return Math.Round(median, 1);
    }

    /// <summary>Include PR activity in the window and old active PRs in the outstanding backlog.</summary>
    public static bool IsCandidate(PullRequest pr, DateTimeOffset cutoff) =>
        (pr.CreationDate is { } created && created >= cutoff) ||
        (pr.ClosedDate is { } closed && closed >= cutoff) ||
        (pr.ClosedDate is null && pr.CreationDate is { } older && older < cutoff &&
            pr.Status.Equals("active", StringComparison.OrdinalIgnoreCase));

    /// <summary>Azure DevOps Area Paths use backslashes; accept slash-separated CLI input.</summary>
    public static string NormalizeAreaPath(string area) =>
        area.Trim().Replace('/', '\\').TrimEnd('\\');

    /// <summary>Only explicitly linked work items with a matching Area Path qualify a PR; optional callback receives processed, total, matched and unlinked counts.</summary>
    public static async Task<(List<PullRequest> Matched, int Unlinked)> CollectAsync(
        AdoClient client, string project, string area, int months, Action<int, int, int, int>? progress = null)
    {
        area = NormalizeAreaPath(area);
        var all = await client.GetPullRequestsAsync(project, null, "all", null);
        var cutoff = new DateTimeOffset(DateTimeOffset.UtcNow.Year, DateTimeOffset.UtcNow.Month, 1,
            0, 0, 0, TimeSpan.Zero).AddMonths(1 - months);
        // Include older PRs closed during the selected period as well.
        var candidates = all.Where(p => IsCandidate(p, cutoff)).ToList();
        var matched = new List<PullRequest>();
        var unlinked = 0;
        var processed = 0;
        foreach (var pr in candidates)
        {
            var ids = await client.GetPullRequestWorkItemIdsAsync(pr);
            if (ids.Count == 0) unlinked++;
            else
            {
                var items = await client.GetWorkItemsAsync(ids.Distinct(), ["System.AreaPath"]);
                if (items.Any(w => TestPlanProgress.InsideArea(w.Field("System.AreaPath"), area)))
                    matched.Add(pr);
            }
            progress?.Invoke(++processed, candidates.Count, matched.Count, unlinked);
        }
        if (candidates.Count == 0) progress?.Invoke(0, 0, 0, 0);
        return (matched, unlinked);
    }

    /// <summary>Report why Area Path matching did not find linked PRs.</summary>
    public static string NoMatchesMessage(string area, int unlinked) =>
        $"No pull requests were matched to Area Path '{area}'. " +
        $"{unlinked} candidate PR(s) have no linked work items; the other candidates have links but none match the specified area. " +
        "Azure DevOps PRs have no Area Path of their own. Link PRs to work items in this area " +
        "or use --scope repository --repo <name> for repository-wide metrics (not Area Path metrics).";

    public static double? Ratio(int numerator, int denominator) =>
        denominator <= 0 ? null : 100.0 * numerator / denominator;

    private static string Percent(int numerator, int denominator) =>
        Ratio(numerator, denominator) is { } ratio ? ratio.ToString("0.#", CultureInfo.InvariantCulture) + "%" : "n/a";

    /// <summary>Average closure time at or above this multiple of the median is called out as skewed by long-running PRs.</summary>
    public const double SkewThreshold = 2.0;

    public static string Html(Report report)
    {
        static string E(string? value) => WebUtility.HtmlEncode(value ?? "");
        static string V(double? value) => value?.ToString("0.#", CultureInfo.InvariantCulture) ?? "n/a";
        var max = Math.Max(1, report.Timeline.SelectMany(m => new[] { m.Opened, m.Closed }).DefaultIfEmpty().Max());
        var sb = new StringBuilder("""
            <!doctype html><html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <meta name="color-scheme" content="light dark">
            <title>Development metrics</title>
            <style>
            :root{color-scheme:light dark;--canvas:#f3f5f8;--surface:#fff;--ink:#172334;--text:#344457;--muted:#5c6b7e;--line:#dce2eb;--accent:#235bbd;--accent2:#168567}
            @media(prefers-color-scheme:dark){:root{--canvas:#101620;--surface:#192331;--ink:#f1f5fb;--text:#d2ddeb;--muted:#a3b3c6;--line:#35465a;--accent:#8eb7ff;--accent2:#59b99d}}
            *{box-sizing:border-box}body{margin:0;padding:32px 18px;background:var(--canvas);color:var(--text);font:15px/1.6 system-ui,Segoe UI,sans-serif}
            main{max-width:1100px;margin:auto;background:var(--surface);border:1px solid var(--line);border-radius:14px;padding:clamp(20px,4vw,52px)}
            h1,h2{color:var(--ink);line-height:1.25}h1{font-size:32px;margin:0 0 8px}h2{font-size:21px;margin:28px 0 12px}
            .muted{color:var(--muted)}.kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(170px,1fr));gap:12px;margin:24px 0}
            .kpi{border:1px solid var(--line);border-radius:10px;padding:16px}.kpi strong{display:block;font-size:26px;color:var(--ink)}.kpi span{color:var(--muted);font-size:13px}.kpi small{display:block;color:var(--muted);font-size:12px;margin-top:4px}.coverage-track{height:12px;border-radius:6px;overflow:hidden;background:var(--line);margin:8px 0}.coverage-fill{height:100%;background:var(--accent2)}.insight{margin:12px 0 24px;color:var(--text);font-size:14px}.story-gaps{margin:-12px 0 24px;font-size:14px}.story-gaps summary{cursor:pointer;color:var(--accent)}.story-gaps ul{margin:8px 0;padding-left:20px}
            table{border-collapse:collapse;width:100%;font-size:14px}th,td{padding:10px;border-bottom:1px solid var(--line);text-align:left}th{color:var(--muted);font-size:12px}
            .bars{min-width:110px;display:flex;gap:5px;align-items:center}.bar{height:9px;min-width:0;border-radius:3px}.opened{background:var(--accent)}.closed{background:var(--accent2)}
            .scroll{overflow-x:auto}.legend{display:flex;gap:18px;font-size:13px;margin:8px 0}.swatch{display:inline-block;width:10px;height:10px;margin-right:6px;border-radius:2px}
            @media print{body{padding:0;background:#fff}main{border:0;padding:0}.bar{-webkit-print-color-adjust:exact;print-color-adjust:exact}}
            </style></head><body><main>
            """);
        sb.Append("<p class=\"muted\">Azure DevOps · Development performance</p><h1>Development metrics</h1><p>")
            .Append(E(report.Project)).Append(report.RepositoryWorkItems is null ? " · Area: " : " · ").Append(E(report.Area))
            .Append("</p><p class=\"muted\">Generated (UTC): ")
            .Append(report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
            .Append(" · Last ").Append(report.Months).Append(" calendar months (current month may be incomplete)</p>");
        if (report.YearlyAchievements is { } achievements)
            sb.Append(YearlyAchievementsHtml(achievements));
        sb.Append(TopLineChart(report));
        sb.Append("<div class=\"kpis\">");
        foreach (var (name, value, context) in new[] {
            ("PRs opened", report.Opened.ToString(CultureInfo.InvariantCulture), ""),
            ("PRs closed", report.Closed.ToString(CultureInfo.InvariantCulture), "closed / opened: " + Percent(report.Closed, report.Opened)),
            ("Average duration (days)", V(report.AverageDays), report.MedianDays is > 0 && report.AverageDays.HasValue ? V(report.AverageDays / report.MedianDays) + "× median" : ""),
            ("Median duration (days)", V(report.MedianDays), ""),
            ("Merged PRs", report.Merged.ToString(CultureInfo.InvariantCulture), Percent(report.Merged, report.Closed) + " of closed PRs"),
            ("Abandoned PRs", report.Abandoned.ToString(CultureInfo.InvariantCulture), Percent(report.Abandoned, report.Closed) + " of closed PRs"),
            ("Open at period end", report.OpenAtEnd.ToString(CultureInfo.InvariantCulture), (report.Opened - report.Closed).ToString("+0;-0;0", CultureInfo.InvariantCulture) + " since period start"),
            (report.RepositoryWorkItems is null ? "PRs in selected area" : "PRs in selected repository", report.MatchedPullRequests.ToString(CultureInfo.InvariantCulture), ""),
            ("Commits", report.Commits.ToString(CultureInfo.InvariantCulture), ""),
            ("Avg commits/PR", V(report.AverageCommitsPerPr), "")
        })
            sb.Append("<div class=\"kpi\"><strong>").Append(E(value)).Append("</strong><span>").Append(E(name))
                .Append("</span><small>").Append(E(context)).Append("</small></div>");
        sb.Append("</div><p class=\"insight\">");
        var net = report.Opened - report.Closed;
        static string More(int count) => count == 1 ? "1 more PR was" : $"{count} more PRs were";
        sb.Append(net > 0 ? $"{More(net)} opened than closed; the backlog grew on a net basis. " :
            net < 0 ? $"{More(-net)} closed than opened; the backlog shrank on a net basis. " :
            "Opening and closure volumes were equal. ");
        if (report.Timeline.Count > 0 && report.Timeline[^1] is { Partial: true } current)
            sb.Append("Totals include ").Append(E(current.Period)).Append(", which is still in progress. ");
        if (report.MedianDays is > 0 && report.AverageDays is { } mean && mean >= SkewThreshold * report.MedianDays.Value)
            sb.Append("Average closure time is ").Append(V(mean / report.MedianDays.Value))
                .Append("× the median, so a few long-running PRs are pulling it up; sort the pull request table by Days open to find them.");
        sb.Append("</p>");
        if (report.RepositoryWorkItems is { } repoScope)
        {
            sb.Append("<h2>Repository work item scope</h2><p class=\"muted\">")
                .Append(repoScope.ScannedPullRequests).Append(" historical PRs inspected; ")
                .Append(repoScope.PullRequestsWithoutLinks).Append(" with no work item links; ")
                .Append(repoScope.UnavailableLinkSources).Append(" link sources unavailable; ")
                .Append(repoScope.ScopedItems).Append(" unique directly linked work items; ")
                .Append(repoScope.UnavailableItemTypes).Append(" item types unavailable.</p>");
            if (!repoScope.CoverageAvailable)
                sb.Append("<p class=\"insight\"><strong>Tests &amp; coverage unavailable:</strong> story or test plan data could not be retrieved. PR metrics and observed annual counts are still available.</p>");
            else if (!repoScope.CoverageComplete)
                sb.Append("<p class=\"insight\"><strong>Incomplete repository coverage scope:</strong> coverage ratios describe only observed items and may not represent the repository as a whole.</p>");
        }
        if (report.RepositoryWorkItems is null && report.YearlyAchievements?.Detection is not null && report.Tests is null)
            sb.Append("<p class=\"insight\"><strong>Tests &amp; coverage unavailable:</strong> area item, story link or test plan data could not be completely retrieved.</p>");
        if (report.Tests is { } tests)
        {
            sb.Append("<h2>Tests &amp; coverage</h2><p class=\"muted\">")
                .Append(report.RepositoryWorkItems is null
                    ? "Area Path snapshot at report generation time; test links and plan assignments are not limited to the PR date range."
                    : "Current snapshot of stories and test cases linked to repository PRs across all available history, plus Tested By links from those stories. Test plan assignments are checked in the selected project only. This snapshot is independent of the PR date range.")
                .Append("</p>");
            void Coverage(string label, int covered, int total, string detail)
            {
                var ratio = Ratio(covered, total);
                sb.Append("<div class=\"kpi\"><span>").Append(E(label)).Append("</span><strong>")
                    .Append(E(Percent(covered, total))).Append("</strong>");
                if (ratio.HasValue)
                    sb.Append("<div class=\"coverage-track\" aria-hidden=\"true\"><div class=\"coverage-fill\" style=\"width:")
                        .Append(Math.Clamp(ratio.Value, 0, 100).ToString("0.##", CultureInfo.InvariantCulture))
                        .Append("%\"></div></div>");
                sb.Append("<small>").Append(E(detail)).Append("</small></div>");
            }
            sb.Append("<div class=\"kpis\">");
            Coverage("Story test traceability", tests.LinkedUserStories, tests.UserStories,
                $"{tests.LinkedUserStories} stories with test cases · {tests.UserStoriesWithoutTests} without · {tests.UserStories} user stories");
            if (tests.StoriesWithAcceptanceCriteria is { } withCriteria &&
                tests.StoriesWithoutAcceptanceCriteria is { } withoutCriteria)
                Coverage("Acceptance criteria present", withCriteria, tests.UserStories,
                    $"{withCriteria} stories with acceptance criteria · {withoutCriteria} without · {tests.UserStories} user stories");
            Coverage("Test plan assignment", tests.TestCases - tests.UnassignedTestCases, tests.TestCases,
                $"{tests.TestCases - tests.UnassignedTestCases} assigned · {tests.UnassignedTestCases} outside plans · {tests.TestCases} test cases · {tests.TestPlans} test plans");
            sb.Append("</div>");
            if (tests.UserStoriesWithoutTests > 0)
                sb.Append("<p class=\"insight\">").Append(E(Percent(tests.UserStoriesWithoutTests, tests.UserStories)))
                    .Append(" of user stories lack explicit test case links. Review whether links or verification are missing; this is not execution or code coverage.</p>");
            if (tests.StoriesWithoutAcceptanceCriteria is { } missing and > 0 && tests.UserStories > 0)
            {
                sb.Append("<p class=\"insight\">").Append(E(Percent(missing, tests.UserStories)))
                    .Append(" of user stories lack acceptance criteria. ");
                if (tests.StoriesWithoutAcceptanceCriteriaAndTests is { } both and > 0)
                    sb.Append(both).Append(both == 1 ? " lacks" : " lack")
                        .Append(" both acceptance criteria and explicit test case links. ");
                if (missing == tests.UserStories)
                    sb.Append("No story has a value in the Acceptance Criteria field (Microsoft.VSTS.Common.AcceptanceCriteria); " +
                        "if your process records criteria elsewhere, this indicator does not apply. ");
                sb.Append("This measures documentation presence, not the quality or testability of the criteria.</p>");
                if (tests.StoriesMissingAcceptanceCriteriaAndTests is { Count: > 0 } gaps)
                {
                    sb.Append("<details class=\"story-gaps\"><summary>Stories missing both (").Append(gaps.Count)
                        .Append(")</summary><ul>");
                    foreach (var gap in gaps.OrderBy(g => g.Id).Take(StoryGapDisplayLimit))
                        sb.Append("<li>").Append(StoryLink(gap.Url, $"#{gap.Id} {gap.Title}")).Append("</li>");
                    sb.Append("</ul>");
                    if (gaps.Count > StoryGapDisplayLimit)
                        sb.Append("<p class=\"muted\">").Append(gaps.Count - StoryGapDisplayLimit)
                            .Append(" more not shown; the JSON output lists every story.</p>");
                    sb.Append("</details>");
                }
            }
        }
        if (report.Tests?.StoryInventory is { } stories)
            sb.Append(StoryInventoryHtml(stories));
        sb.Append("<h2>Monthly pull requests</h2><div class=\"legend\"><span><i class=\"swatch opened\"></i>Opened</span><span><i class=\"swatch closed\"></i>Closed</span></div>")
            .Append("<div class=\"scroll\"><table><thead><tr><th>Month (UTC)</th><th>Opened</th><th>Closed</th><th>Net change</th><th>Closed / opened</th><th>Average days to close</th><th>Median days</th><th>Volume</th></tr></thead><tbody>");
        foreach (var m in report.Timeline)
        {
            sb.Append("<tr><td>").Append(E(m.Period)).Append(m.Partial ? " (partial)" : "").Append("</td><td>").Append(m.Opened)
                .Append("</td><td>").Append(m.Closed).Append("</td><td>").Append((m.Opened - m.Closed).ToString("+0;-0;0", CultureInfo.InvariantCulture))
                .Append("</td><td>").Append(E(Percent(m.Closed, m.Opened))).Append("</td><td>").Append(V(m.AverageDays))
                .Append("</td><td>").Append(V(m.MedianDays))
                .Append("</td><td><div class=\"bars\" aria-label=\"Opened ").Append(m.Opened)
                .Append(", closed ").Append(m.Closed).Append("\"><div class=\"bar opened\" style=\"width:")
                .Append(m.Opened * 100 / max).Append("%\"></div><div class=\"bar closed\" style=\"width:")
                .Append(m.Closed * 100 / max).Append("%\"></div></div></td></tr>");
        }
        sb.Append("</tbody></table></div>").Append(InteractiveChart(report)).Append("<h2>Scope and definitions</h2><p class=\"muted\">")
            .Append(report.RepositoryWorkItems is null
                ? "A PR belongs to the selected Area Path only if it is linked to at least one work item in that area or a child area. "
                : "All PRs in the selected repository qualify, including PRs without linked work items. Annual work item counts use explicit links from all available repository PRs plus verified test cases linked from those user stories, not Area Path or the selected PR month window. ")
            .Append("Unlinked PRs among the date-range candidates: ").Append(report.UnlinkedPullRequests).Append(". ")
            .Append("Opened and closed are separate monthly event counts, not a cohort conversion rate. ")
            .Append("Closed / opened compares those two counts; above 100% means more PRs were closed than opened. ")
            .Append("The month containing the report time is still in progress and is marked partial. ")
            .Append("Days open is closure minus creation, or the time open so far for PRs still open. ")
            .Append("Closed includes completed and abandoned PRs; average duration uses closure minus creation time and excludes records without valid dates. ")
            .Append(report.RepositoryWorkItems is null
                ? "Missing or unlinked work items can cause undercounting. Times are UTC.</p>"
                : "Missing work item links can cause undercounting of work item achievements, not repository PR counts. Times are UTC.</p>");
        sb.Append(PrInventoryHtml(report));
        sb.Append("</main></body></html>");
        return sb.ToString();
    }

    /// <summary>Escaped, complete inventory of the PRs included in the selected scope and period.</summary>
    public static string PrInventoryHtml(Report report)
    {
        static string E(string? v) => WebUtility.HtmlEncode(v ?? "");
        var sb = new StringBuilder();
        sb.Append("<section id=\"pr-inventory\"><h2>Pull requests in scope</h2>")
            .Append("<p class=\"muted\">Includes matching PRs opened or closed during the period, plus older PRs still active. ")
            .Append("Commit counts represent commits associated with each PR; missing counts are excluded from the average. ")
            .Append("Unavailable commit counts: ").Append(report.CommitCountUnavailable).Append(".</p>")
            .Append("""
                <div class="pr-table-tools">
                  <label for="pr-table-filter">Filter table</label>
                  <input id="pr-table-filter" type="search" placeholder="Search PRs…" autocomplete="off">
                  <span id="pr-table-count" aria-live="polite"></span>
                  <label>Rows <select id="pr-table-size"><option>25</option><option>50</option><option>100</option></select></label>
                  <button type="button" id="pr-table-prev">Previous</button>
                  <span id="pr-table-page"></span>
                  <button type="button" id="pr-table-next">Next</button>
                </div>
                """)
            .Append("<div class=\"scroll\"><table id=\"pr-table\"><thead><tr><th>PR ID</th><th>Title</th><th>Created by</th>")
            .Append("<th>Source branch</th><th>Target branch</th><th>Days open</th><th>Approved by</th><th>Closed by</th></tr></thead><tbody>");
        foreach (var pr in report.PullRequests ?? [])
            sb.Append("<tr data-opened-month=\"").Append(E(pr.OpenedMonth))
                .Append("\" data-closed-month=\"").Append(E(pr.ClosedMonth))
                .Append("\" data-valid-duration=\"").Append(pr.HasValidDuration ? "true" : "false")
                .Append("\"><td>").Append(pr.PrId).Append("</td><td>").Append(E(pr.Title))
                .Append("</td><td>").Append(E(pr.CreatedBy)).Append("</td><td>")
                .Append(E(pr.SourceBranch)).Append("</td><td>").Append(E(pr.TargetBranch))
                .Append("</td><td data-sort=\"")
                .Append(pr.DaysOpen?.ToString("0.#", CultureInfo.InvariantCulture) ?? "").Append("\">")
                .Append(pr.DaysOpen is { } days ? days.ToString("0.#", CultureInfo.InvariantCulture) + (pr.StillOpen ? " (still open)" : "") : "—")
                .Append("</td><td>").Append(E(string.IsNullOrEmpty(pr.ApprovedBy) ? "—" : pr.ApprovedBy))
                .Append("</td><td>").Append(E(string.IsNullOrEmpty(pr.ClosedBy) ? "—" : pr.ClosedBy))
                .Append("</td></tr>");
        return sb.Append("""
            </tbody></table></div></section>
            <style>
            .pr-table-tools{display:flex;flex-wrap:wrap;align-items:center;gap:10px;margin:16px 0;font-size:13px}
            .pr-table-tools input{flex:1 1 180px;min-width:120px;padding:7px;border:1px solid var(--line);background:var(--surface);color:var(--text);border-radius:7px}
            .pr-table-tools select,.pr-table-tools button{font:inherit;padding:6px 9px;border:1px solid var(--line);border-radius:6px;background:var(--surface);color:var(--text)}
            .pr-table-tools button:not(:disabled){cursor:pointer}
            .pr-table-tools button:disabled{opacity:.45}
            #pr-table th button{font:inherit;font-weight:600;color:inherit;border:0;background:none;cursor:pointer;text-align:left;padding:0}
            #pr-table th button:focus-visible,.pr-table-tools :focus-visible{outline:2px solid var(--accent);outline-offset:2px}
            #pr-table tbody tr[hidden]{display:none}
            </style>
            <script>
            (() => {
              const table = document.getElementById('pr-table');
              if (!table) return;
              const rows = [...table.tBodies[0].rows];
              const filter = document.getElementById('pr-table-filter');
              const size = document.getElementById('pr-table-size');
              const count = document.getElementById('pr-table-count');
              const previous = document.getElementById('pr-table-prev');
              const next = document.getElementById('pr-table-next');
              const pageLabel = document.getElementById('pr-table-page');
              let page = 0, sortColumn = -1, descending = false;
              let selectedMonths = new Set(), selectedMetric = 'opened';
              const headers = [...table.tHead.rows[0].cells];
              headers.forEach((th, column) => {
                const button = document.createElement('button');
                button.type = 'button';
                button.textContent = th.textContent;
                th.replaceChildren(button);
                button.addEventListener('click', () => {
                  descending = sortColumn === column ? !descending : false;
                  sortColumn = column; page = 0; update();
                });
              });
              function update() {
                const query = filter.value.trim().toLowerCase();
                const filtered = rows.filter(row => {
                  const period = selectedMetric === 'opened' ? row.dataset.openedMonth : row.dataset.closedMonth;
                  const matchesMonth = selectedMonths.size === 0 || (selectedMonths.has(period) &&
                    (selectedMetric !== 'duration' || row.dataset.validDuration === 'true'));
                  return matchesMonth && row.textContent.toLowerCase().includes(query);
                });
                if (sortColumn >= 0) {
                  filtered.sort((a, b) => {
                    const leftCell = a.cells[sortColumn], rightCell = b.cells[sortColumn];
                    if ('sort' in leftCell.dataset) {
                      // Numeric column; rows without a value stay last in either direction.
                      const leftNumber = leftCell.dataset.sort === '' ? null : Number(leftCell.dataset.sort);
                      const rightNumber = rightCell.dataset.sort === '' ? null : Number(rightCell.dataset.sort);
                      if (leftNumber === null || rightNumber === null)
                        return (leftNumber === null) - (rightNumber === null);
                      return descending ? rightNumber - leftNumber : leftNumber - rightNumber;
                    }
                    const left = leftCell.textContent.trim();
                    const right = rightCell.textContent.trim();
                    const result = sortColumn === 0
                      ? Number(left) - Number(right)
                      : left.localeCompare(right, undefined, {numeric: true, sensitivity: 'base'});
                    return descending ? -result : result;
                  });
                }
                const perPage = Number(size.value);
                const pages = Math.max(1, Math.ceil(filtered.length / perPage));
                page = Math.min(page, pages - 1);
                rows.forEach(row => { row.hidden = true; });
                const visible = filtered.slice(page * perPage, (page + 1) * perPage);
                visible.forEach(row => { row.hidden = false; table.tBodies[0].appendChild(row); });
                count.textContent = filtered.length + ' / ' + rows.length + ' PRs';
                pageLabel.textContent = (page + 1) + ' / ' + pages;
                previous.disabled = page === 0;
                next.disabled = page >= pages - 1;
                headers.forEach((th, i) => th.setAttribute('aria-sort',
                  i === sortColumn ? (descending ? 'descending' : 'ascending') : 'none'));
              }
              document.addEventListener('metric-month-filter', event => {
                selectedMonths = new Set(event.detail.months);
                selectedMetric = event.detail.metric;
                page = 0; update();
              });
              filter.addEventListener('input', () => { page = 0; update(); });
              size.addEventListener('change', () => { page = 0; update(); });
              previous.addEventListener('click', () => { if (page > 0) { page--; update(); } });
              next.addEventListener('click', () => { page++; update(); });
              update();
            })();
            </script>
            """).ToString();
    }

    /// <summary>Offline SVG trend above KPIs; switches units instead of mixing counts and days.</summary>
    public static string TopLineChart(Report report)
    {
        static string Points(IReadOnlyList<Month> months, Func<Month, double?> selector)
        {
            var values = months.Select(selector).ToArray();
            var maximum = Math.Max(1, values.Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty().Max());
            var span = Math.Max(1, values.Length - 1);
            return string.Join(" ", values.Select((v, i) => v is null ? null :
                $"{(40 + i * 680.0 / span).ToString("0.##", CultureInfo.InvariantCulture)},{(170 - v.Value * 135 / maximum).ToString("0.##", CultureInfo.InvariantCulture)}")
                .Where(v => v is not null));
        }
        var sb = new StringBuilder("""
            <section class="top-trend" aria-labelledby="top-trend-heading">
            <div class="top-trend-heading"><h2 id="top-trend-heading">KPI development</h2>
            <div class="top-trend-controls" role="group" aria-label="Choose trend KPI">
            <button type="button" class="trend-choice" data-series="opened" aria-pressed="true">Opened</button>
            <button type="button" class="trend-choice" data-series="closed" aria-pressed="false">Closed</button>
            <button type="button" class="trend-choice" data-series="duration" aria-pressed="false">Average days</button>
            </div></div>
            <svg class="top-trend-plot" viewBox="0 0 760 210" role="img" aria-label="Monthly KPI trend; detailed values in the table below">
            <line x1="40" y1="170" x2="720" y2="170" stroke="currentColor" opacity=".28"/>
            <line x1="40" y1="102.5" x2="720" y2="102.5" stroke="currentColor" opacity=".12"/>
            <line x1="40" y1="35" x2="720" y2="35" stroke="currentColor" opacity=".12"/>
            """);
        foreach (var (key, selector, color) in new (string Key, Func<Month, double?> Selector, string Color)[]
        {
            ("opened", m => m.Opened, "var(--accent)"),
            ("closed", m => m.Closed, "var(--accent2)"),
            ("duration", m => m.AverageDays, "var(--accent)")
        })
        {
            sb.Append("<g class=\"trend-series\" data-series=\"").Append(key).Append("\"");
            if (key != "opened") sb.Append(" hidden");
            sb.Append("><polyline fill=\"none\" stroke=\"").Append(color)
                .Append("\" stroke-width=\"3\" stroke-linecap=\"round\" stroke-linejoin=\"round\" points=\"")
                .Append(Points(report.Timeline, selector)).Append("\"/>");
            var maximum = Math.Max(1, report.Timeline.Select(selector).Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty().Max());
            var span = Math.Max(1, report.Timeline.Count - 1);
            for (var i = 0; i < report.Timeline.Count; i++)
            {
                var month = report.Timeline[i];
                var value = selector(month);
                if (!value.HasValue) continue;
                var x = (40 + i * 680.0 / span).ToString("0.##", CultureInfo.InvariantCulture);
                var y = (170 - value.Value * 135 / maximum).ToString("0.##", CultureInfo.InvariantCulture);
                sb.Append("<circle cx=\"").Append(x).Append("\" cy=\"").Append(y)
                    .Append("\" r=\"4\" fill=\"").Append(color).Append("\"><title>")
                    .Append(month.Period).Append(": ").Append(value.Value.ToString("0.#", CultureInfo.InvariantCulture))
                    .Append(key == "duration" ? " days" : " PRs").Append("</title></circle>");
            }
            sb.Append("</g>");
        }
        var labelSpan = Math.Max(1, report.Timeline.Count - 1);
        for (var i = 0; i < report.Timeline.Count; i++)
        {
            var month = report.Timeline[i];
            var date = DateTime.ParseExact(month.Period, "yyyy-MM", CultureInfo.InvariantCulture);
            var label = new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }[date.Month - 1];
            if (date.Month == 1 || i == 0) label += " " + date.Year.ToString(CultureInfo.InvariantCulture);
            var x = (40 + i * 680.0 / labelSpan).ToString("0.##", CultureInfo.InvariantCulture);
            sb.Append("<text x=\"").Append(x).Append("\" y=\"200\" font-size=\"11\" text-anchor=\"middle\" fill=\"currentColor\">")
                .Append(label).Append("</text>");
        }
        sb.Append("""
            </svg><p class="muted" id="top-trend-status" aria-live="polite">Opened PRs · monthly values</p><p class="muted">Monthly UTC trend · select a metric to compare months. Exact values are listed below.</p>
            </section>
            <style>
            .top-trend{margin:24px 0;padding:20px;border:1px solid var(--line);border-radius:10px}
            .top-trend-heading{display:flex;align-items:center;justify-content:space-between;gap:16px;flex-wrap:wrap}
            .top-trend-heading h2{margin:0}.top-trend-controls{display:flex;gap:6px;flex-wrap:wrap}
            .trend-choice{font:inherit;font-size:13px;cursor:pointer;border:1px solid var(--line);background:transparent;color:var(--text);border-radius:6px;padding:6px 10px}
            .trend-choice[aria-pressed="true"]{border-color:var(--accent);color:var(--accent);font-weight:700}
            .trend-choice:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
            .top-trend-plot{display:block;width:100%;height:auto;max-height:310px;margin-top:16px;overflow:visible}
            .trend-series[hidden]{display:none}
            </style>
            <script>
            (() => {
              const section = document.querySelector('.top-trend');
              if (!section) return;
              const buttons = [...section.querySelectorAll('.trend-choice')];
              const groups = [...section.querySelectorAll('.trend-series')];
              buttons.forEach(button => button.addEventListener('click', () => {
                const selected = button.dataset.series;
                buttons.forEach(item => item.setAttribute('aria-pressed', String(item === button)));
                groups.forEach(group => {
                  if (group.dataset.series === selected) group.removeAttribute("hidden");
                  else group.setAttribute("hidden", "");
                });
                const current = groups.find(group => group.dataset.series === selected);
                const labels = {opened: 'Opened PRs', closed: 'Closed PRs', duration: 'Average days to close'};
                const status = section.querySelector('#top-trend-status');
                if (status) status.textContent = (labels[selected] || selected) +
                  (current && current.querySelectorAll('circle').length > 0
                    ? ' · monthly values' : ' · no data for this period');
              }));
            })();
            </script>
            """);
        return sb.ToString();
    }

    /// <summary>Offline interactive chart with keyboard-accessible metric selection.</summary>
    public static string InteractiveChart(Report report)
    {
        var sb = new StringBuilder();
        sb.Append("<section aria-label=\"Monthly KPI chart\"><h2>Interactive monthly trend</h2>")
            .Append("<p class=\"muted\">Choose a metric and select one or more months to filter the pull request table below. Opened uses creation month; Closed and Average days use closure month (Average days includes valid durations only).</p>")
            .Append("<div class=\"metric-controls\"><button type=\"button\" class=\"metric-choice\" data-metric=\"opened\" aria-pressed=\"true\">Opened</button>")
            .Append("<button type=\"button\" class=\"metric-choice\" data-metric=\"closed\" aria-pressed=\"false\">Closed</button>")
            .Append("<button type=\"button\" class=\"metric-choice\" data-metric=\"duration\" aria-pressed=\"false\">Average days to close</button><button type=\"button\" id=\"metric-reset\" class=\"metric-choice\">Reset months</button></div>")
            .Append("<div id=\"metric-chart\" class=\"metric-chart\" role=\"group\" aria-label=\"Monthly metric values\">");
        foreach (var month in report.Timeline)
        {
            sb.Append("<button type=\"button\" class=\"metric-month\" aria-pressed=\"false\" data-period=\"")
                .Append(month.Period).Append("\" data-opened=\"").Append(month.Opened)
                .Append("\" data-closed=\"").Append(month.Closed).Append("\" data-duration=\"")
                .Append(month.AverageDays?.ToString("0.#", CultureInfo.InvariantCulture) ?? "")
                .Append("\"><span class=\"metric-amount\"></span><span class=\"metric-column\"><span class=\"metric-fill\"></span></span>")
                .Append("<span class=\"metric-period\">").Append(month.Period).Append("</span></button>");
        }
        sb.Append("</div><p id=\"metric-selection\" class=\"muted\" aria-live=\"polite\">All months · no month filter.</p></section>");
        sb.Append("""
            <style>
              .metric-controls{display:flex;gap:8px;flex-wrap:wrap;margin:16px 0}
              .metric-choice{font:inherit;color:var(--text);background:var(--surface);border:1px solid var(--line);border-radius:8px;padding:7px 12px;cursor:pointer}
              .metric-choice:disabled{opacity:.45;cursor:default}
              .metric-choice:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
              .metric-choice[aria-pressed="true"]{border-color:var(--accent);color:var(--accent);font-weight:700}
              .metric-chart{display:flex;gap:8px;overflow-x:auto;align-items:stretch;padding:12px 0 8px;border-bottom:1px solid var(--line)}
              .metric-month{font:inherit;cursor:pointer;flex:1 0 56px;min-width:56px;max-width:120px;display:flex;flex-direction:column;align-items:center;gap:6px;border:1px solid transparent;border-radius:8px;background:transparent;color:var(--text);padding:8px 3px}
              .metric-month:hover,.metric-month:focus-visible{border-color:var(--accent)}
              .metric-month[aria-pressed="true"]{background:var(--canvas);border-color:var(--accent)}
              .metric-column{width:24px;height:135px;display:flex;align-items:flex-end;background:var(--canvas);border-radius:5px;overflow:hidden}
              .metric-fill{display:block;width:100%;min-height:2px;background:var(--accent);border-radius:4px 4px 0 0}
              .metric-period{font-size:11px;white-space:nowrap}.metric-amount{font-size:12px;font-weight:700}
              @media print{.metric-choice{display:none}.metric-chart{overflow:visible}.metric-month{min-width:0;flex-basis:0}.metric-fill{print-color-adjust:exact;-webkit-print-color-adjust:exact}}
            </style>
            <script>
            (() => {
              const chart = document.getElementById('metric-chart');
              if (!chart) return;
              const months = [...chart.querySelectorAll('.metric-month')];
              const choices = [...document.querySelectorAll('.metric-choice[data-metric]')];
              const detail = document.getElementById('metric-selection');
              const reset = document.getElementById('metric-reset');
              const selected = new Set();
              let activeMetric = 'opened';
              function applyFilter() {
                months.forEach(node => node.setAttribute('aria-pressed', String(selected.has(node.dataset.period))));
                reset.disabled = selected.size === 0;
                detail.textContent = selected.size === 0 ? 'All months · no month filter.' :
                  'Selected: ' + [...selected].sort().join(', ') + ' · ' +
                  (activeMetric === 'opened' ? 'Opened' : activeMetric === 'closed' ? 'Closed' : 'Average days to close');
                document.dispatchEvent(new CustomEvent('metric-month-filter', {
                  detail: { months: [...selected], metric: activeMetric }
                }));
              }
              const value = (node, metric) => Number(node.dataset[metric] || 0);
              function render(metric) {
                const max = Math.max(1, ...months.map(node => value(node, metric)));
                choices.forEach(button => button.setAttribute('aria-pressed', String(button.dataset.metric === metric)));
                months.forEach(node => {
                  const amount = value(node, metric);
                  const isDuration = metric === 'duration';
                  node.querySelector('.metric-fill').style.height = (amount / max * 100) + '%';
                  node.querySelector('.metric-amount').textContent = isDuration ? (node.dataset.duration || 'n/a') : amount;
                  node.title = node.dataset.period + ': ' + (isDuration ? 'Average days' : metric) + ' ' + (isDuration ? (node.dataset.duration || 'n/a') : amount);
                });
              }
              choices.forEach(button => button.addEventListener('click', () => {
                activeMetric = button.dataset.metric;
                render(activeMetric);
                applyFilter();
              }));
              months.forEach(node => node.addEventListener('click', () => {
                const period = node.dataset.period;
                if (selected.has(period)) selected.delete(period); else selected.add(period);
                applyFilter();
              }));
              reset.addEventListener('click', () => { selected.clear(); applyFilter(); });
              render(activeMetric);
              applyFilter();
            })();
            </script>
            """);
        return sb.ToString();
    }

    /// <summary>Write bounded progress updates to stderr, leaving stdout machine-readable.</summary>
    private const int ProgressBarWidth = 20;
    private const int ProgressUpdateIntervalPercent = 5;

    public static Action<int, int, int, int> Progress(TextWriter writer, bool interactive)
    {
        var lastPercent = -1;
        return (done, total, matched, unlinked) =>
        {
            var percent = total == 0 ? 100 : done * 100 / total;
            if (done != total && percent / ProgressUpdateIntervalPercent == lastPercent / ProgressUpdateIntervalPercent) return;
            lastPercent = percent;
            var line = $"{Bar(percent)} ({done}/{total}) matched: {matched}, unlinked: {unlinked}";
            if (interactive)
            {
                writer.Write("\r" + line + (done == total ? "\n" : ""));
                writer.Flush();
            }
            else writer.WriteLine(line);
        };
    }

    private static string Bar(int percent)
    {
        var filled = Math.Clamp(percent, 0, 100) * ProgressBarWidth / 100;
        return $"[{new string('#', filled)}{new string('-', ProgressBarWidth - filled)}] {percent,3}%";
    }

    /// <summary>Render labelled stage progress, with bounded log output and no stdout writes.</summary>
    public static Action<string, int, int> StageProgress(TextWriter writer, bool interactive)
    {
        string? lastStage = null;
        var lastBucket = -1;
        var lastLength = 0;
        var lineOpen = false;
        return (stage, done, total) =>
        {
            if (stage != lastStage)
            {
                // Never let a new stage overwrite an unfinished interactive line.
                if (lineOpen) writer.Write("\n");
                lineOpen = false;
                lastStage = stage;
                lastBucket = -1;
                lastLength = 0;
            }
            var percent = total == 0 ? 100 : (int)(100L * done / total);
            var bucket = percent / ProgressUpdateIntervalPercent;
            if (done != total && bucket == lastBucket) return;
            lastBucket = bucket;
            var line = $"{stage}: {Bar(percent)} ({done}/{total})";
            if (interactive)
            {
                writer.Write("\r" + line.PadRight(lastLength) + (done == total ? "\n" : ""));
                lastLength = line.Length;
                lineOpen = done != total;
                writer.Flush();
            }
            else writer.WriteLine(line);
        };
    }

    /// <summary>Missing data is reported explicitly (null) rather than treated as zero.</summary>
    static async Task<T?> TryFetchAsync<T>(Func<Task<T>> fetch) where T : class
    {
        try { return await fetch(); }
        catch (AdoException) { return null; }
    }

    public static async Task<int> RunAsync(Context ctx)
    {
        var area = ctx.Args.Get("--area");
        if (string.IsNullOrWhiteSpace(area) && ctx.Args.Get("--scope") != "repository")
            throw AdoException.Usage("--area is required (example: ado metrics --area Product\\ALPHA)");
        var format = ctx.Args.Get("--format") ?? (ctx.Json ? "json" : "html");
        if (format is not ("html" or "json"))
            throw AdoException.Usage("--format must be html or json");
        var value = ctx.Args.Get("--months") ?? "12";
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var months) || months is < 1 or > 60)
            throw AdoException.Usage("--months must be between 1 and 60");
        var project = ctx.RequireProject();
        var scope = ctx.Args.Get("--scope") ?? "area";
        if (scope == "area" && area is not null)
        {
            var normalized = NormalizeAreaPath(area);
            if (normalized != area) Console.Error.WriteLine($"Normalized Area Path: {normalized}");
            area = normalized;
        }
        if (scope is not ("area" or "repository"))
            throw AdoException.Usage("--scope must be area or repository");
        Console.Error.WriteLine($"Metrics: project={project}, scope={scope}, months={months}");
        List<PullRequest> matched;
        List<PullRequest>? repositoryHistory = null;
        int unlinked;
        string displayedArea = area ?? "";
        if (scope == "repository")
        {
            var repo = ctx.Args.Get("--repo") ?? ctx.Repo;
            if (string.IsNullOrWhiteSpace(repo))
                throw AdoException.Usage("--scope repository requires --repo <name> or a detected git repository");
            Console.Error.WriteLine($"Fetching pull requests from repository {repo}...");
            var all = await ctx.Client.GetPullRequestsAsync(project, repo, "all", null);
            repositoryHistory = all;
            Console.Error.WriteLine($"Fetched {all.Count} pull requests.");
            var cutoff = new DateTimeOffset(DateTimeOffset.UtcNow.Year, DateTimeOffset.UtcNow.Month,
                1, 0, 0, 0, TimeSpan.Zero).AddMonths(1 - months);
            matched = all.Where(p => IsCandidate(p, cutoff)).ToList();
            unlinked = 0;
            displayedArea = $"Repository: {repo} (not Area Path filtered)";
        }
        else
        {
            Console.Error.WriteLine($"Fetching project pull requests and matching linked work items in {area}...");
            var selectedArea = area ?? throw AdoException.Usage("--area is required for area scope");
            (matched, unlinked) = await CollectAsync(ctx.Client, project, selectedArea, months,
                Progress(Console.Error, !Console.IsErrorRedirected));
            if (matched.Count == 0)
                Console.Error.WriteLine("Warning: " + NoMatchesMessage(selectedArea, unlinked));
        }
        Console.Error.WriteLine($"Matched {matched.Count} pull requests; unlinked candidates: {unlinked}. Calculating KPIs...");
        var report = Aggregate(project, displayedArea, months, DateTimeOffset.UtcNow, matched, unlinked);
        var includeDevelopers = ctx.Args.Has("--developers");
        var stage = includeDevelopers ? "Commits and discussions" : "Commit counts";
        Console.Error.WriteLine(includeDevelopers
            ? $"Fetching commits and discussion threads for {matched.Count} PRs..."
            : $"Fetching commit counts for {matched.Count} PRs...");
        var inventory = new List<PrDetail>();
        var developerInputs = new List<DeveloperMetrics.Input>();
        int commitErrors = 0, threadErrors = 0;
        var stageProgress = StageProgress(Console.Error, !Console.IsErrorRedirected);
        stageProgress(stage, 0, matched.Count);
        for (var i = 0; i < matched.Count; i++)
        {
            var pr = matched[i];
            // Fetch both sources of a PR together so --developers does not double the wall-clock time.
            var commitsTask = TryFetchAsync(() => ctx.Client.GetPullRequestCommitsAsync(pr));
            var threadsTask = includeDevelopers
                ? TryFetchAsync(() => ctx.Client.GetPullRequestThreadsAsync(pr))
                : Task.FromResult<List<PrThread>?>(null);
            var commits = await commitsTask;
            var threads = await threadsTask;
            if (commits is null) commitErrors++;
            if (!includeDevelopers) inventory.Add(Detail(pr, commits?.Count, report.GeneratedAt));
            if (includeDevelopers)
            {
                if (threads is null) threadErrors++;
                developerInputs.Add(new DeveloperMetrics.Input(pr, commits, threads));
            }
            stageProgress(stage, i + 1, matched.Count);
        }
        if (commitErrors > 0)
            Console.Error.WriteLine($"Warning: commit counts unavailable for {commitErrors} PRs.");
        if (threadErrors > 0)
            Console.Error.WriteLine($"Warning: discussion threads unavailable for {threadErrors} PRs; comment counts are lower bounds.");
        if (includeDevelopers)
        {
            Console.Error.WriteLine("Collecting work item contribution history...");
            var workItems = await WorkItemContributionMetrics.CollectAsync(ctx.Client, report, scope == "area" ? area : null,
                matched, ctx.Args.Get("--workitem-types"), ctx.Args.Get("--resolved-states"), ctx.Args.Get("--closed-states"));
            if (workItems.Unavailable > 0)
                Console.Error.WriteLine($"Warning: {workItems.Unavailable} work item sources unavailable; observed counts may be incomplete.");
            var dashboard = DeveloperMetrics.CreateDashboard(report, developerInputs, workItems);
            Console.Error.WriteLine($"Rendering {format.ToUpperInvariant()} developer report...");
            return WriteOutput(ctx, format == "json"
                ? JsonSerializer.Serialize(dashboard, Json.Options) + "\n" : DeveloperMetrics.DashboardHtml(dashboard));
        }
        report = WithPullRequests(report, inventory);
        var classifier = new WorkItemTypeClassifier(await TryFetchAsync(() => ctx.Client.GetWorkItemTypesAsync(project)),
            ctx.Args.Get("--type-aliases"));
        if (scope == "area")
        {
            var selectedAreaForTests = area ?? throw AdoException.Usage("--area is required for test coverage");
            Console.Error.WriteLine("Collecting yearly work item achievements...");
            var (ids, items, complete) = await CollectAreaAchievementItemsAsync(ctx.Client, project, selectedAreaForTests, stageProgress);
            var achievements = AggregateYearlyAchievements(report.GeneratedAt, ids, items, complete, classifier);
            var storyIds = items.Where(item => classifier.TypeOf(item) == "User Story").Select(item => item.Id).Order().ToArray();
            var caseIds = items.Where(item => classifier.TypeOf(item) == "Test Case").Select(item => item.Id).ToHashSet();
            var links = await CollectStoryTestLinksAsync(ctx.Client, storyIds, items, classifier, stageProgress);
            report = report with { YearlyAchievements = achievements with
            {
                Detection = new(ids.Count, 0, links.UnavailableTargets.Count, links.UnavailableStories, links.NonTestTargets)
            } };
            if (!achievements.Complete)
                Console.Error.WriteLine("Warning: annual achievements may be incomplete.");
            if (complete && items.Count == ids.Count && items.All(item => classifier.TypeOf(item).Length > 0) && links.Complete)
            {
                try
                {
                    report = report with { Tests = await CollectScopedTestMetricsAsync(ctx.Client, project, links, caseIds, "area",
                        message => Console.Error.WriteLine(message), stageProgress) };
                }
                catch (AdoException) { Console.Error.WriteLine("Warning: area test plan data unavailable."); }
            }
            if (report.Tests is null)
                Console.Error.WriteLine("Warning: area test coverage unavailable; PR and annual metrics retained.");
        }
        else if (repositoryHistory is not null)
        {
            Console.Error.WriteLine("Collecting work items linked to repository PRs across all available history...");
            report = await CollectRepositoryMetricsAsync(ctx.Client, report, repositoryHistory, matched,
                message => Console.Error.WriteLine(message), stageProgress, classifier);
        }
        Console.Error.WriteLine($"Rendering {format.ToUpperInvariant()} report...");
        return WriteOutput(ctx, format == "json" ? JsonSerializer.Serialize(report, Json.Options) + "\n" : Html(report));
    }

    static int WriteOutput(Context ctx, string output)
    {
        if (ctx.Args.Get("--output") is { } path)
        {
            File.WriteAllText(path, output);
            Console.Error.WriteLine($"Wrote development metrics to {path}");
        }
        else Console.Write(output);
        return 0;
    }
}
