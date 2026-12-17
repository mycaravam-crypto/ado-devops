namespace AdoCli.Tests;

using System.Net;
using System.Text.Json;
using AdoCli.Api;
using AdoCli.Cli;
using Xunit;

public sealed class DevelopmentMetricsRepositoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static PullRequest Pr(int id, DateTimeOffset created) =>
        new(id, "Title", null, "completed", new IdentityRef("Dev"),
            new Repository(Guid.Empty, "backend", null, null, null, new ProjectRef("Platform")),
            "refs/heads/f", "refs/heads/main", null, null, null, created, created.AddDays(1));

    private sealed class Router(Func<string, HttpResponseMessage> route) : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Urls { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var url = request.RequestUri!.ToString();
            Urls.Enqueue(url);
            return Task.FromResult(route(url));
        }
    }

    [Fact]
    public async Task RepositoryMetricsUseAllHistoryAndSharedCoverageWithoutChangingPrWindow()
    {
        var older = Pr(1, Now.AddYears(-4));
        var newer = Pr(2, Now.AddDays(-2));
        var unlinked = Pr(3, Now.AddDays(-4));
        var handler = new Router(url =>
            url.Contains("/pullrequests/1/workitems") ? StubHandler.Json("""{"value":[{"id":"10"},{"id":"11"}]}""") :
            url.Contains("/pullrequests/2/workitems") ? StubHandler.Json("""{"value":[{"id":"10"},{"id":"12"}]}""") :
            url.Contains("/pullrequests/3/workitems") ? StubHandler.Json("""{"value":[]}""") :
            url.Contains("ids=99,100") ? StubHandler.Json("""
                {"value":[{"id":99,"fields":{"System.WorkItemType":"Testfall","System.CreatedDate":"2024-01-01T00:00:00Z"}},
                {"id":100,"fields":{"System.WorkItemType":"Fehler","System.CreatedDate":"2024-01-01T00:00:00Z"}}]}
                """) :
            url.Contains("/wit/workitems?") ? StubHandler.Json("""
                {"value":[{"id":10,"fields":{"System.WorkItemType":"User Story","System.CreatedDate":"2022-01-01T00:00:00Z"}},
                {"id":11,"fields":{"System.WorkItemType":"Test Case","System.CreatedDate":"2023-01-01T00:00:00Z"}},
                {"id":12,"fields":{"System.WorkItemType":"Bug","System.CreatedDate":"2026-01-01T00:00:00Z"}}]}
                """) :
            url.Contains("/wit/workitems/10?") ? StubHandler.Json("""
                {"id":10,"fields":{"System.WorkItemType":"User Story","System.Title":"Story","System.State":"Active",
                "Microsoft.VSTS.Common.AcceptanceCriteria":"<p>Criterion</p>"},
                "relations":[{"rel":"Microsoft.VSTS.Common.TestedBy-Forward","url":"https://tfs/_apis/wit/workItems/99"},
                {"rel":"Microsoft.VSTS.Common.TestedBy-Forward","url":"https://tfs/_apis/wit/workItems/100"},
                {"rel":"Microsoft.VSTS.Common.TestedBy-Forward","url":"https://tfs/_apis/wit/workItems/11"}]}
                """) :
            url.Contains("/test/plans/1/suites/2/testcases") ? StubHandler.Json("""{"value":[{"testCase":{"id":99}}]}""") :
            url.Contains("/test/plans/1/suites") ? StubHandler.Json("""{"value":[{"id":2,"name":"Suite"}]}""") :
            url.Contains("/test/plans?") ? StubHandler.Json("""{"value":[{"id":1,"name":"Plan"}]}""") :
            throw new InvalidOperationException(url));

        var report = DevelopmentMetrics.Aggregate("Platform", "Repository: backend", 1, Now, [newer, unlinked], 0);
        var result = await DevelopmentMetrics.CollectRepositoryMetricsAsync(new AdoClient("https://tfs", "pat", handler: handler),
            report, [older, newer, newer, unlinked], [newer, unlinked]);

        Assert.Equal(2, result.MatchedPullRequests);
        Assert.Equal(1, result.UnlinkedPullRequests);
        Assert.Equal(3, result.RepositoryWorkItems!.ScannedPullRequests);
        Assert.Equal(1, result.RepositoryWorkItems.PullRequestsWithoutLinks);
        Assert.True(result.RepositoryWorkItems.CoverageComplete);
        Assert.True(result.YearlyAchievements!.Complete);
        Assert.Equal(4, result.YearlyAchievements.Years.Sum(y => y.WorkItemsCreated));
        Assert.Equal(1, result.YearlyAchievements.Detection!.IndirectTestCases);
        Assert.Equal(1, result.YearlyAchievements.Detection.NonTestTargets);
        Assert.Equal(1, result.YearlyAchievements.Years.Single(y => y.Year == 2024).CreatedByType["Test Case"]);
        Assert.Equal(2022, result.YearlyAchievements.Years[0].Year);
        Assert.Equal(1, result.YearlyAchievements.Years[0].CreatedByType["User Story"]);
        Assert.Equal(2, result.YearlyAchievements.Years.Sum(y => y.CreatedByType["Test Case"]));
        Assert.Equal(1, result.Tests!.UserStories);
        Assert.Equal(1, result.Tests.LinkedUserStories);
        Assert.Equal(1, result.Tests.StoriesWithAcceptanceCriteria);
        Assert.Equal(2, result.Tests.TestCases);
        Assert.Equal(1, result.Tests.TestPlans);
        Assert.Equal(1, result.Tests.UnassignedTestCases);
        Assert.Single(result.Tests.StoryInventory!);
        Assert.DoesNotContain(handler.Urls, url => url.Contains("/wit/wiql"));
        Assert.Single(handler.Urls.Where(url => url.Contains("/pullrequests/2/workitems")));
        var html = DevelopmentMetrics.Html(result);
        Assert.Contains("Yearly achievements", html);
        Assert.Contains("Test design candidates", html);
        Assert.Contains("PRs in selected repository", html);
        Assert.DoesNotContain("A PR belongs to the selected Area Path", html);
        Assert.Contains("repository PRs across all available history", html);
        Assert.Contains("RepositoryWorkItems", JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task LinkFailureAndMissingTypesAreDisclosedWithoutExcludingPrs()
    {
        var one = Pr(1, Now.AddDays(-2));
        var two = Pr(2, Now.AddDays(-3));
        var handler = new Router(url =>
            url.Contains("/pullrequests/1/workitems") ? new HttpResponseMessage(HttpStatusCode.Forbidden) :
            url.Contains("/pullrequests/2/workitems") ? StubHandler.Json("""{"value":[{"id":"10"}]}""") :
            url.Contains("/wit/workitems?") ? StubHandler.Json("""{"value":[]}""") :
            throw new InvalidOperationException(url));
        var report = DevelopmentMetrics.Aggregate("Platform", "Repository: backend", 1, Now, [one, two], 0);
        var result = await DevelopmentMetrics.CollectRepositoryMetricsAsync(new AdoClient("https://tfs", "pat", handler: handler),
            report, [one, two], [one, two]);
        Assert.Equal(2, result.MatchedPullRequests);
        Assert.Equal(0, result.UnlinkedPullRequests);
        Assert.False(result.YearlyAchievements!.Complete);
        Assert.False(result.YearlyAchievements.QueryComplete);
        Assert.Equal(1, result.YearlyAchievements.UnavailableItems);
        Assert.Equal(1, result.RepositoryWorkItems!.UnavailableLinkSources);
        Assert.Equal(1, result.RepositoryWorkItems.UnavailableItemTypes);
        Assert.False(result.RepositoryWorkItems.CoverageComplete);
        Assert.Contains("Incomplete repository coverage scope", DevelopmentMetrics.Html(result));
    }

    [Fact]
    public async Task CoverageFailurePreservesAnnualAndPrMetrics()
    {
        var pr = Pr(1, Now.AddDays(-2));
        var handler = new Router(url =>
            url.Contains("/pullrequests/1/workitems") ? StubHandler.Json("""{"value":[{"id":"10"}]}""") :
            url.Contains("/wit/workitems?") ? StubHandler.Json("""
                {"value":[{"id":10,"fields":{"System.WorkItemType":"User Story","System.CreatedDate":"2024-01-01T00:00:00Z"}}]}
                """) :
            url.Contains("/wit/workitems/10?") ? new HttpResponseMessage(HttpStatusCode.Forbidden) :
            throw new InvalidOperationException(url));
        var report = DevelopmentMetrics.Aggregate("Platform", "Repository: backend", 1, Now, [pr], 0);
        var result = await DevelopmentMetrics.CollectRepositoryMetricsAsync(new AdoClient("https://tfs", "pat", handler: handler),
            report, [pr], [pr]);
        Assert.Null(result.Tests);
        Assert.False(result.RepositoryWorkItems!.CoverageAvailable);
        Assert.False(result.YearlyAchievements!.Complete);
        Assert.Equal(1, result.YearlyAchievements.Detection!.UnavailableStorySources);
        Assert.Equal(1, result.YearlyAchievements.Years.Sum(y => y.WorkItemsCreated));
        Assert.Equal(1, result.MatchedPullRequests);
        Assert.Contains("Tests &amp; coverage unavailable", DevelopmentMetrics.Html(result));
    }
}
