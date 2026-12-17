namespace AdoCli.Cli;

using AdoCli.Api;

public static partial class DevelopmentMetrics
{
    private const string RepositoryAchievementScope =
        "Work items directly linked to repository PRs across all available history plus verified story-linked test cases; all visible types and states";

    public sealed record RepositoryWorkItemScope(int ScannedPullRequests, int PullRequestsWithoutLinks,
        int UnavailableLinkSources, int ScopedItems, int UnavailableItemTypes, bool CoverageAvailable)
    {
        public bool CoverageComplete => CoverageAvailable && UnavailableLinkSources == 0 && UnavailableItemTypes == 0;
    }

    /// <summary>Repository work item attribution uses explicit links from all historical PRs.
    /// Include verified story-linked test cases using the optional shared classifier. The rolling PR window affects only PR metrics.</summary>
    public static async Task<Report> CollectRepositoryMetricsAsync(AdoClient client, Report report,
        IEnumerable<PullRequest> history, IEnumerable<PullRequest> candidates,
        Action<string>? progress = null, Action<string, int, int>? stageProgress = null,
        WorkItemTypeClassifier? classifier = null)
    {
        classifier ??= new();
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
            .Where(item => classifier.TypeOf(item).Length > 0).ToArray();
        var storyIds = typed.Where(item => classifier.TypeOf(item) == "User Story")
            .Select(item => item.Id).Order().ToArray();
        var caseIds = typed.Where(item => classifier.TypeOf(item) == "Test Case")
            .Select(item => item.Id).ToHashSet();
        var links = await CollectStoryTestLinksAsync(client, storyIds, typed, classifier, stageProgress);
        var additionalCases = links.VerifiedCases.Values.Where(item => !ids.Contains(item.Id)).ToArray();
        var annualIds = ids.Union(additionalCases.Select(item => item.Id)).Union(links.UnavailableTargets).ToHashSet();
        var typedIds = typed.Select(item => item.Id).ToHashSet();
        var annualItems = typed.Concat(links.VerifiedCases.Values.Where(item => !typedIds.Contains(item.Id))).ToArray();
        var achievements = AggregateYearlyAchievements(report.GeneratedAt, annualIds, annualItems,
            unavailableLinks == 0 && links.UnavailableStories == 0, classifier) with
        {
            Scope = RepositoryAchievementScope,
            Detection = new(ids.Count, additionalCases.Length, links.UnavailableTargets.Count, links.UnavailableStories, links.NonTestTargets)
        };

        progress?.Invoke($"Repository work items: {ids.Count} directly linked IDs, {additionalCases.Length} additional verified test cases, {unavailableLinks} unavailable PR link sources, {ids.Count - typed.Length} unavailable item types.");
        TestMetrics? tests = null;
        try
        {
            if (links.Complete)
                tests = await CollectScopedTestMetricsAsync(client, report.Project, links, caseIds, "repository", progress, stageProgress);
        }
        catch (AdoException) { /* Retain the annual and PR metrics. */ }
        if (tests is null)
            progress?.Invoke("Warning: repository test coverage unavailable; PR metrics and annual achievements are retained.");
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
