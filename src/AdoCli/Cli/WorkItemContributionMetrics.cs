namespace AdoCli.Cli;

using System.Globalization;
using System.Text.Json;
using AdoCli.Api;

/// <summary>Historical work item activity, without exporting work item content or identity aliases.</summary>
public static class WorkItemContributionMetrics
{
    public sealed record Event(int Id, int Revision, IdentityRef? Author, DateTimeOffset? Date,
        bool Created, bool Updated, bool Comment, bool Resolved, bool Closed, bool Reopened);
    public sealed record Collection(IReadOnlyList<Event> Events, int ScopedItems, int Unavailable, string Scope,
        string[] Types, string[] ResolvedStates, string[] ClosedStates);

    /// <summary>Azure DevOps returns at most this many work items from one WIQL query.</summary>
    public const int WiqlLimit = 20000;

    static readonly string[] SubstantiveFields = ["System.Title", "System.Description", "System.State",
        "System.AssignedTo", "System.AreaPath", "System.IterationPath", "System.Tags",
        "Microsoft.VSTS.Common.AcceptanceCriteria", "Microsoft.VSTS.Common.Priority",
        "Microsoft.VSTS.TCM.ReproSteps", "Microsoft.VSTS.TCM.SystemInfo", "Microsoft.VSTS.TCM.Steps"];
    static string[] Values(string? value, string[] defaults) =>
        value is null ? defaults : value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>Query current Area Path candidates or work items linked to scoped PRs, then retrieve their histories.</summary>
    public static async Task<Collection> CollectAsync(AdoClient client, DevelopmentMetrics.Report report, string? area,
        IEnumerable<PullRequest> prs, string? types = null, string? resolved = null, string? closed = null)
    {
        var typeFilter = Values(types, []);
        var resolvedStates = Values(resolved, ["Resolved"]);
        var closedStates = Values(closed, ["Closed", "Done"]);
        var scope = area is null ? "Work items linked to scoped PRs" : "Current Area Path and descendants";
        var ids = new HashSet<int>();
        var missing = 0;
        var utc = report.GeneratedAt.ToUniversalTime();
        var start = new DateTimeOffset(utc.Year, utc.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1 - report.Months);
        if (area is not null)
        {
            try
            {
                // Without $top the server rejects queries matching more than its limit instead of truncating;
                // ask for at most the limit and report a full result as incomplete coverage.
                ids.UnionWith(await client.QueryWorkItemIdsAsync(report.Project, new WorkItemFilter
                {
                    Everyone = true, States = ["any"], Area = area, Types = typeFilter,
                    Wiql = $"[System.ChangedDate] >= {AdoClient.Literal(start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))}"
                }, WiqlLimit));
                if (ids.Count >= WiqlLimit) missing++;
            }
            catch (AdoException) { missing++; }
        }
        else
        {
            foreach (var pr in prs.DistinctBy(p => (p.Repository.Id, p.PullRequestId)))
            {
                try { ids.UnionWith(await client.GetPullRequestWorkItemIdsAsync(pr)); }
                catch (AdoException) { missing++; }
            }
        }

        var events = new List<Event>();
        var observed = 0;
        // Bound concurrency and retain only event metadata, not revision text.
        foreach (var chunk in ids.Order().Chunk(8))
        {
            var results = await Task.WhenAll(chunk.Select(async id =>
            {
                try
                {
                    var history = await client.GetWorkItemRevisionsAsync(report.Project, id);
                    var ordered = history.OrderBy(w => w.Rev).ToArray();
                    if (ordered.Length == 0 || ordered.Where((w, i) => w.Id != id || w.Rev != i + 1).Any())
                        return (Available: false, InScope: false, Events: Array.Empty<Event>());
                    if (typeFilter.Length > 0 && !typeFilter.Contains(ordered[^1].Field("System.WorkItemType"), StringComparer.OrdinalIgnoreCase))
                        return (Available: true, InScope: false, Events: Array.Empty<Event>());
                    return (Available: true, InScope: true, Events: Extract(ordered, resolvedStates, closedStates).ToArray());
                }
                catch (AdoException) { return (Available: false, InScope: false, Events: Array.Empty<Event>()); }
            }));
            foreach (var result in results)
            {
                if (!result.Available) missing++;
                if (result.InScope) observed++;
                events.AddRange(result.Events);
            }
        }
        return new(events, observed, missing, scope, typeFilter, resolvedStates, closedStates);
    }

    /// <summary>One event per revision; creation uses CreatedBy/Date, later changes use ChangedBy/Date.</summary>
    public static IEnumerable<Event> Extract(IEnumerable<WorkItem> history, string[] resolvedStates, string[] closedStates)
    {
        WorkItem? previous = null;
        foreach (var revision in history.OrderBy(w => w.Rev).DistinctBy(w => w.Rev))
        {
            var created = revision.Rev == 1;
            var oldState = previous?.Field("System.State") ?? "";
            var newState = revision.Field("System.State");
            var changedState = previous is not null && oldState.Length > 0 && newState.Length > 0 &&
                !string.Equals(oldState, newState, StringComparison.OrdinalIgnoreCase);
            bool In(string state, string[] states) => states.Contains(state, StringComparer.OrdinalIgnoreCase);
            var updated = previous is not null && SubstantiveFields.Any(field => previous.Value(field) != revision.Value(field));
            var historyText = revision.Field("System.History");
            var comment = !string.IsNullOrWhiteSpace(historyText) && historyText != previous?.Field("System.History");
            yield return new(revision.Id, revision.Rev ?? 0,
                Identity(revision, created ? "System.CreatedBy" : "System.ChangedBy"),
                Date(revision, created ? "System.CreatedDate" : "System.ChangedDate"),
                created, updated, comment,
                changedState && !In(oldState, resolvedStates) && In(newState, resolvedStates),
                changedState && !In(oldState, closedStates) && In(newState, closedStates),
                changedState && In(oldState, closedStates) && !In(newState, closedStates) && !In(newState, resolvedStates));
            previous = revision;
        }
    }

    static IdentityRef? Identity(WorkItem item, string field)
    {
        var value = item.Fields.GetValueOrDefault(field);
        if (value.ValueKind == JsonValueKind.Object)
        {
            string? Get(string name) => value.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            return new IdentityRef(Get("displayName") ?? "") { Id = Get("id"), UniqueName = Get("uniqueName") };
        }
        return value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? new IdentityRef(value.GetString()!) : null;
    }

    static DateTimeOffset? Date(WorkItem item, string field) =>
        DateTimeOffset.TryParse(item.Field(field), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var date) ? date : null;
}
