namespace AdoCli.Cli;

using AdoCli.Api;

public static partial class DevelopmentMetrics
{
    private const string RepositoryAchievementScope =
        "Work items directly linked to repository PRs across all available history; all visible types and states";

    public sealed record RepositoryWorkItemScope(int ScannedPullRequests, int PullRequestsWithoutLinks,
        int UnavailableLinkSources, int ScopedItems, int UnavailableItemTypes, bool CoverageAvailable)
    {
        public bool CoverageComplete => CoverageAvailable && UnavailableLinkSources == 0 && UnavailableItemTypes == 0;
    }

    /// <summary>Repository work item attribution uses explicit links from all historical PRs.
    /// The rolling PR window affects only PR metrics, not annual achievements or current coverage.</summary>
    public static async Task<Report> CollectRepositoryMetricsAsync(AdoClient client, Report report,
        IEnumerable<PullRequest> history, IEnumerable<PullRequest> candidates,
        Action<string>? progress = null, Action<string, int, int>? stageProgress = null)
    {
        var prs = history.DistinctBy(pr => (pr.Repository.Id, pr.PullRequestId)).ToArray();
        var candidateKeys = candidates.Select(pr => (pr.Repository.Id, pr.PullRequestId)).ToHashSet();
        var ids = new HashSet<int>();
        int noLinks = 0, unavailableLinks = 0, unlinkedCandidates = 0, scanned = 0;
        stageProgress?.Invoke("Repository PR links", 0, prs.Length);
        // Bounded concurrency: one link request per historical PR, not per work item.
        foreach (var chunk in prs.Chunk(8))
        {
            var results = await Task.WhenAll(chunk.Select(async pr =>
                (Pr: pr, Ids: await TryFetchAsync(() => client.GetPullRequestWorkItemIdsAsync(pr)))));
            foreach (var result in results)
            {
                if (result.Ids is null) unavailableLinks++;
                else if (result.Ids.Count == 0)
                {
                    noLinks++;
                    if (candidateKeys.Contains((result.Pr.Repository.Id, result.Pr.PullRequestId))) unlinkedCandidates++;
                }
                else ids.UnionWith(result.Ids);
                stageProgress?.Invoke("Repository PR links", ++scanned, prs.Length);
            }
        }

        var items = new List<WorkItem>();
        int checkedItems = 0;
        stageProgress?.Invoke("Repository work items", 0, ids.Count);
        foreach (var chunk in ids.Order().Chunk(200))
        {
            var batch = await TryFetchAsync(() => client.GetWorkItemsAsync(chunk, ["System.CreatedDate", "System.WorkItemType"]));
            if (batch is not null) items.AddRange(batch.Where(item => ids.Contains(item.Id)));
            stageProgress?.Invoke("Repository work items", checkedItems += chunk.Length, ids.Count);
        }

        var typed = items.DistinctBy(item => item.Id)
            .Where(item => !string.IsNullOrWhiteSpace(item.Field("System.WorkItemType"))).ToArray();
        var achievements = AggregateYearlyAchievements(report.GeneratedAt, ids, items, unavailableLinks == 0)
            with { Scope = RepositoryAchievementScope };
        var storyIds = typed.Where(item => item.Field("System.WorkItemType").Trim().Equals("User Story", StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Id).Order().ToArray();
        var caseIds = typed.Where(item => item.Field("System.WorkItemType").Trim().Equals("Test Case", StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Id).ToHashSet();

        progress?.Invoke($"Repository work items: {ids.Count} unique IDs, {unavailableLinks} unavailable PR link sources, {ids.Count - typed.Length} unavailable item types.");
        TestMetrics? tests = null;
        // A failed story or plan read cannot be treated as evidence of missing coverage.
        try
        {
            tests = await CollectScopedTestMetricsAsync(client, report.Project, storyIds, caseIds, "repository", progress, stageProgress);
        }
        catch (AdoException) { progress?.Invoke("Warning: repository test coverage unavailable; PR metrics and annual achievements are retained."); }
        if (!achievements.Complete)
            progress?.Invoke($"Warning: annual achievements may be incomplete ({achievements.UnavailableItems} unavailable items).");

        return report with
        {
            UnlinkedPullRequests = unlinkedCandidates,
            YearlyAchievements = achievements,
            Tests = tests,
            RepositoryWorkItems = new(prs.Length, noLinks, unavailableLinks, ids.Count, ids.Count - typed.Length, tests is not null)
        };
    }
}
