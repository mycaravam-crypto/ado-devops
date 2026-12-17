namespace AdoCli.Cli;

using AdoCli.Api;

public static partial class DevelopmentMetrics
{
    private sealed record StoryTestLinks(IReadOnlyList<WorkItem> Stories, IReadOnlyDictionary<int, WorkItem> VerifiedCases,
        HashSet<int> UnavailableTargets, int UnavailableStories, int NonTestTargets)
    {
        public bool Complete => UnavailableTargets.Count == 0 && UnavailableStories == 0;
        public HashSet<int> CasesFor(WorkItem story) => LinkedTestCaseIds(story).Where(VerifiedCases.ContainsKey).ToHashSet();
    }

    /// <summary>Read story relations once and validate target types in batches.</summary>
    private static async Task<StoryTestLinks> CollectStoryTestLinksAsync(AdoClient client,
        IReadOnlyList<int> storyIds, IReadOnlyList<WorkItem> directItems, WorkItemTypeClassifier classifier,
        Action<string, int, int>? stageProgress)
    {
        var stories = new List<WorkItem>();
        int checkedStories = 0;
        stageProgress?.Invoke("Story links", 0, storyIds.Count);
        foreach (var id in storyIds)
        {
            var story = await TryFetchAsync(() => client.GetWorkItemWithRelationsAsync(id));
            if (story is not null && story.Id == id && classifier.TypeOf(story) == "User Story") stories.Add(story);
            stageProgress?.Invoke("Story links", ++checkedStories, storyIds.Count);
        }
        var targets = stories.SelectMany(LinkedTestCaseIds).ToHashSet();
        var known = directItems.Where(item => targets.Contains(item.Id) && classifier.TypeOf(item).Length > 0)
            .DistinctBy(item => item.Id).ToDictionary(item => item.Id);
        var missing = targets.Where(id => !known.ContainsKey(id)).Order().ToArray();
        int checkedTargets = 0;
        stageProgress?.Invoke("Validate test links", 0, missing.Length);
        foreach (var chunk in missing.Chunk(200))
        {
            var batch = await TryFetchAsync(() => client.GetWorkItemsAsync(chunk, ["System.WorkItemType", "System.CreatedDate"]));
            if (batch is not null)
                foreach (var item in batch.Where(item => chunk.Contains(item.Id) && classifier.TypeOf(item).Length > 0))
                    known.TryAdd(item.Id, item);
            stageProgress?.Invoke("Validate test links", checkedTargets += chunk.Length, missing.Length);
        }
        var cases = known.Values.Where(item => classifier.TypeOf(item) == "Test Case").ToDictionary(item => item.Id);
        return new(stories, cases, targets.Where(id => !known.ContainsKey(id)).ToHashSet(),
            storyIds.Count - stories.Count, known.Count - cases.Count);
    }
}
