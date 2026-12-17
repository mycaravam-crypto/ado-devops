namespace AdoCli.Tests;

using AdoCli.Api;
using AdoCli.Cli;
using Xunit;

public sealed class DeveloperMetricsTests
{
    static readonly DateTimeOffset Now = new(2026, 10, 15, 0, 0, 0, TimeSpan.Zero);
    static readonly IdentityRef Alice = new("Alice") { Id = "00000000-0000-0000-0000-000000000001", UniqueName = "alice@example.test" };
    static readonly IdentityRef Bob = new("Bob") { Id = "00000000-0000-0000-0000-000000000002", UniqueName = "bob@example.test" };
    static readonly Repository Repo = new(Guid.Empty, "repo", null, null, null, new ProjectRef("Project"));
    static PullRequest Pr(int id) => new(id, "Title", null, "completed", Alice, Repo,
        "refs/heads/feature", "refs/heads/main", null, null, null, Now.AddDays(-20), Now.AddDays(-10));
    static DevelopmentMetrics.Report Report(params PullRequest[] prs) =>
        DevelopmentMetrics.Aggregate("Project", "Area", 2, Now, prs, 0);

    [Fact]
    public void AttributesIndependentEventsByMonthAndDeduplicatesCommits()
    {
        var a = Pr(1);
        var b = Pr(2);
        var commit = new Commit("abc", null, new GitUser("Git Bob", Now.AddDays(-18).UtcDateTime, Bob.UniqueName));
        var threads = new List<PrThread> { new(1, [
            new(1, Bob, Now.AddDays(-4), "text"), new(2, Bob, Now.AddDays(-3), "text"),
            new(3, Alice, Now.AddDays(-2), "text"), new(4, Bob, Now, "system"),
            new(5, Bob, Now, "text", true), new(6, Bob, Now.AddDays(1), "text")
        ]) };
        var result = DeveloperMetrics.Aggregate(Report(a,b),
            [new(a,[commit],threads),new(b,[commit],[])]);
        var aliceSep = Assert.Single(result.Rows, r => r.Developer == "Alice" && r.Month == "2026-09");
        var aliceOct = Assert.Single(result.Rows, r => r.Developer == "Alice" && r.Month == "2026-10");
        var bobSep = Assert.Single(result.Rows, r => r.Developer == "Bob" && r.Month == "2026-09");
        var bobOct = Assert.Single(result.Rows, r => r.Developer == "Bob" && r.Month == "2026-10");
        Assert.Equal(2, aliceSep.Opened);
        Assert.Equal(2, aliceOct.Merged);
        Assert.Equal(10, aliceOct.MedianMergeDays);
        Assert.Equal(1, aliceOct.Comments);
        Assert.Equal(0, aliceOct.PeerComments);
        Assert.Equal(1, bobSep.Commits);
        Assert.Equal(2, bobOct.Comments);
        Assert.Equal(2, bobOct.PeerComments);
        Assert.Equal(1, bobOct.PeerPrs);
        Assert.True(bobOct.Partial);
    }

    [Fact]
    public void MissingSourcesAreReportedAndUnknownGitIdentityIsNotJoinedByName()
    {
        var a = Pr(1);
        var b = Pr(2);
        var result = DeveloperMetrics.Aggregate(Report(a,b),
            [new(a,null,null),new(b,[new Commit("x", null, new GitUser("Alice", Now.UtcDateTime,"different@example.test"))],[])]);
        Assert.Equal(1, result.CommitSourcesUnavailable);
        Assert.Equal(1, result.DiscussionSourcesUnavailable);
        Assert.Equal(1, result.UnverifiedIdentities);
        Assert.Equal(0, result.Rows.Where(r => r.Developer == "Alice").Sum(r => r.Commits));
        Assert.Equal(1, result.Rows.Where(r => r.Developer.Contains("unverified identity")).Sum(r => r.Commits));
        var html = DeveloperMetrics.DashboardHtml(DeveloperMetrics.CreateDashboard(Report(a,b),
            [new(a,null,null),new(b,[new Commit("x", null, new GitUser("Alice", Now.UtcDateTime,"different@example.test"))],[])]));
        Assert.Contains("developer-metrics", html);
        Assert.Contains("dev-month", html);
        Assert.DoesNotContain("different@example.test", html);
    }

    [Fact]
    public void HtmlEscapesContributorLabelsAndHandlesEmptyScope()
    {
        var a = Pr(1) with { CreatedBy = new IdentityRef("<script>bad</script>") };
        var html = DeveloperMetrics.DashboardHtml(DeveloperMetrics.CreateDashboard(Report(a), [new(a,[],[])]));
        Assert.Contains("&lt;script&gt;bad&lt;/script&gt;", html);
        Assert.DoesNotContain("<script>bad</script>", html);
        Assert.Contains("&lt;script&gt;bad&lt;/script&gt; (unverified identity)</span>", html);
        Assert.Empty(DeveloperMetrics.Aggregate(Report(), []).Rows);
    }

    [Fact]
    public void DashboardHasDedicatedVisualsAndSafeEmbeddedData()
    {
        var a = Pr(1) with { CreatedBy = new IdentityRef("</script><script>unsafe</script>") };
        var dashboard = DeveloperMetrics.CreateDashboard(Report(a), [new(a, [], [])]);
        var html = DeveloperMetrics.DashboardHtml(dashboard);
        Assert.Contains("Developer contribution by month", html);
        Assert.Contains("id=\"dev-people\"", html);
        Assert.Contains("id=\"dev-comparison\"", html);
        Assert.Contains("id=\"dev-donut\"", html);
        Assert.Contains("id=\"dev-trend\"", html);
        Assert.Contains("id=\"dev-heat\"", html);
        Assert.Contains("id=\"dev-table\"", html);
        Assert.Contains("value=\"2026-09\" selected", html);
        Assert.Contains("&lt;/script&gt;&lt;script&gt;unsafe&lt;/script&gt;", html);
        Assert.DoesNotContain("</script><script>unsafe</script>", html);
        Assert.DoesNotContain("Pull requests in scope", html);
        Assert.DoesNotContain("Tests &amp; coverage", html);
        Assert.Equal("ado.developer-metrics/v1", dashboard.Format);
        Assert.Equal(2, dashboard.Timeline.Count);
    }

    [Fact]
    public void AnnualAggregationDeduplicatesPeerPrsAndUsesOriginalDurations()
    {
        var a = Pr(1) with { CreationDate = Now.AddMonths(-2), ClosedDate = Now.AddMonths(-2).AddDays(1) };
        var b = Pr(2) with { CreationDate = Now.AddMonths(-1), ClosedDate = Now.AddMonths(-1).AddDays(9) };
        var c = Pr(3) with { CreationDate = Now.AddMonths(-1), ClosedDate = Now.AddMonths(-1).AddDays(10) };
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 24, Now, [a,b,c], 0);
        var threads = new List<PrThread> { new(1, [
            new(1, Bob, Now.AddMonths(-2), "text"), new(2, Bob, Now.AddMonths(-1), "text")
        ]) };
        var dashboard = DeveloperMetrics.CreateDashboard(report, [new(a, [], threads), new(b, [], []), new(c, [], [])]);
        var alice = Assert.Single(dashboard.Developers.YearRows, r => r.Developer == "Alice" && r.Month == "2026");
        var bob = Assert.Single(dashboard.Developers.YearRows, r => r.Developer == "Bob" && r.Month == "2026");
        Assert.Equal(3, alice.Merged);
        Assert.Equal(9, alice.MedianMergeDays);
        Assert.Equal(2, bob.PeerComments);
        Assert.Equal(1, bob.PeerPrs);
        Assert.Equal(2, dashboard.Developers.Rows.Where(r => r.Developer == "Bob").Sum(r => r.PeerPrs));
        Assert.True(alice.Partial);
        var years = DeveloperMetrics.Years(dashboard.Timeline);
        Assert.False(Assert.Single(years, y => y.Year == "2025").Partial);
        Assert.True(Assert.Single(years, y => y.Year == "2026").Partial);
        var html = DeveloperMetrics.DashboardHtml(dashboard);
        Assert.Contains("value=\"2025\">2025 (full year)", html);
        Assert.Contains("value=\"2026\">2026 (partial: 9/12 complete months + current month)", html);
        Assert.Contains("value=\"2024\">2024 (partial: 2/12 months)", html);
        Assert.Contains("yearRows", html);
    }

    [Fact]
    public void YearEndingWithTheCurrentMonthIsNotDescribedAsTwelveObservedMonths()
    {
        var timeline = Enumerable.Range(1, 12).Select(m => new DeveloperMetrics.Period($"2026-{m:00}", m == 12)).ToArray();
        var year = Assert.Single(DeveloperMetrics.Years(timeline));
        Assert.True(year.Partial);
        Assert.Equal(11, year.CompleteMonths);
        Assert.Equal("partial: 11/12 complete months + current month", year.Describe());
        var full = Assert.Single(DeveloperMetrics.Years(timeline.Select(p => p with { Partial = false }).ToArray()));
        Assert.Equal("full year", full.Describe());
    }

    [Fact]
    public void EmptyDashboardKeepsReportingMonths()
    {
        var dashboard = DeveloperMetrics.CreateDashboard(Report(), []);
        Assert.Empty(dashboard.Developers.Rows);
        Assert.Equal(2, dashboard.Timeline.Count);
        Assert.Contains("value=\"2026-09\" selected", DeveloperMetrics.DashboardHtml(dashboard));
    }

    [Fact]
    public void WorkItemOnlyContributorsAndAnnualDistinctInteractions()
    {
        var events = new WorkItemContributionMetrics.Event[]
        {
            new(42, 1, Bob, Now.AddMonths(-1), true, false, false, false, false, false),
            new(42, 2, Bob, Now.AddDays(-1), false, true, true, true, false, false),
            new(42, 2, Bob, Now.AddDays(-1), false, true, true, true, false, false)
        };
        var collection = new WorkItemContributionMetrics.Collection(events, 1, 0, "Area", [], ["Resolved"], ["Closed"]);
        var result = DeveloperMetrics.Aggregate(Report(), [], collection);
        var annual = Assert.Single(result.YearRows);
        Assert.Equal("Bob", annual.Developer);
        Assert.Equal(1, annual.WorkItemsCreated);
        Assert.Equal(1, annual.WorkItemsUpdated);
        Assert.Equal(1, annual.WorkItemsInteracted);
        Assert.Equal(1, annual.WorkItemComments);
        Assert.Equal(1, annual.WorkItemsResolved);
        Assert.Equal(2, annual.WorkItemRevisions);
        Assert.Equal(2, result.Rows.Sum(r => r.WorkItemsInteracted));
        Assert.Equal(100d, Assert.Single(result.DefaultIndices, r => r.Period == "2026").Index);
        var missing = DeveloperMetrics.Aggregate(Report(), [], collection with { Unavailable = 1 });
        Assert.Null(Assert.Single(missing.DefaultIndices, r => r.Period == "2026").Index);
    }

    [Fact]
    public void IndexNormalizesDimensionsAndOmitsZeroMeans()
    {
        var a = new DeveloperMetrics.Row("A", "2026-10", false, 0, 12, 0, 0, 0, 0, 8, null) { WorkItemsInteracted = 24 };
        var b = a with { Developer = "B", Merged = 8, PeerPrs = 10, WorkItemsInteracted = 20 };
        var c = a with { Developer = "C", Merged = 4, PeerPrs = 12, WorkItemsInteracted = 16 };
        var coverage = new DeveloperMetrics.Summary([], 0, 0, 0, 0, 0) { WorkItemsCollected = true };
        var scores = ContributionIndex.Calculate([a,b,c], coverage);
        Assert.Equal(116.6666666667, scores[0].Index!.Value, 8);
        Assert.Equal(100d, scores[0].Median);
        Assert.Equal(16.6666666667, scores[0].DeviationPercent!.Value, 8);
        Assert.Equal(115d, ContributionIndex.Calculate([a,b,c], coverage with { WorkItemSourcesUnavailable = 1 })[0].Index);
        var zero = a with { Merged = 0, PeerPrs = 0, WorkItemsInteracted = 0 };
        Assert.Null(Assert.Single(ContributionIndex.Calculate([zero], coverage)).Index);
    }

    [Fact]
    public void PullRequestWithoutCreatorIsCountedAsUnattributed()
    {
        var a = Pr(1) with { CreatedBy = null! };
        var result = DeveloperMetrics.Aggregate(Report(Pr(2)), [new(a, [], [])]);
        Assert.Empty(result.Rows);
        Assert.Equal(2, result.UnattributedEvents);
    }
}

[Collection("Console output tests")]
public sealed class DeveloperMetricsCommandTests
{
    /// <summary>Routes requests by URL, since commits and threads of a PR are fetched concurrently.</summary>
    sealed class RoutingHandler(Func<string, HttpResponseMessage> route) : HttpMessageHandler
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
    public async Task DevelopersFlagFetchesThreadsAndReturnsDedicatedJson()
    {
        var now = DateTimeOffset.UtcNow;
        string D(TimeSpan ago) => (now - ago).ToString("O");
        const string Repo = """{"id":"22222222-2222-2222-2222-222222222222","name":"backend","project":{"name":"Platform"}}""";
        const string Alice = """{"displayName":"Alice","id":"aaaaaaaa-0000-0000-0000-000000000001","uniqueName":"Alice@Example.test"}""";
        const string Bob = """{"displayName":"Bob","id":"bbbbbbbb-0000-0000-0000-000000000002","uniqueName":"bob@example.test"}""";
        string Pr(int id) => $$"""
            {"pullRequestId":{{id}},"title":"T{{id}}","status":"completed","createdBy":{{Alice}},"repository":{{Repo}},
             "sourceRefName":"refs/heads/f{{id}}","targetRefName":"refs/heads/main",
             "creationDate":"{{D(TimeSpan.FromHours(30))}}","closedDate":"{{D(TimeSpan.FromHours(6))}}"}
            """;
        var commits = $$$"""
            {"value":[{"commitId":"abc","author":{"name":"alice git","email":"alice@example.test","date":"{{{D(TimeSpan.FromHours(20))}}}"}}]}
            """;
        var threads = $$"""
            {"value":[{"id":1,"comments":[
              {"id":1,"author":{{Bob}},"publishedDate":"{{D(TimeSpan.FromHours(10))}}","commentType":"text","content":"secret body"},
              {"id":2,"author":{{Bob}},"publishedDate":"{{D(TimeSpan.FromHours(9))}}","commentType":"system"}]}]}
            """;
        var handler = new RoutingHandler(url =>
            url.Contains("/workitems") ? StubHandler.Json("""{"value":[]}""") :
            url.Contains("/pullrequests/8/threads") ? new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden) :
            url.Contains("/threads") ? StubHandler.Json(threads) :
            url.Contains("/commits") ? StubHandler.Json(commits) :
            StubHandler.Json($$"""{"value":[{{Pr(7)}},{{Pr(8)}}]}"""));
        var ctx = new Context(Args.Parse(["metrics", "--scope", "repository", "--repo", "backend", "--project", "Platform",
            "--months", "3", "--developers", "--format", "json"]), new Config(), new AdoClient("https://tfs", "pat", handler: handler));

        var original = Console.Out;
        using var writer = new StringWriter();
        try
        {
            Console.SetOut(writer);
            Assert.Equal(0, await DevelopmentMetrics.RunAsync(ctx));
        }
        finally { Console.SetOut(original); }

        Assert.Contains(handler.Urls, u => u.Contains("/pullrequests/7/threads"));
        var output = writer.ToString();
        Assert.DoesNotContain("secret body", output);
        Assert.DoesNotContain("example.test", output, StringComparison.OrdinalIgnoreCase);
        var root = System.Text.Json.Nodes.JsonNode.Parse(output)!;
        Assert.Equal("ado.developer-metrics/v1", (string?)root["format"]);
        Assert.Null(root["pullRequests"]);
        Assert.Null(root["tests"]);
        Assert.Null(root["opened"]);
        var developers = root["developers"]!;
        Assert.Equal(2, (int)developers["scopedPrs"]!);
        Assert.Equal(1, (int)developers["discussionSourcesUnavailable"]!);
        Assert.Equal(0, (int)developers["commitSourcesUnavailable"]!);
        var rows = developers["rows"]!.AsArray();
        Assert.Equal(1, rows.Where(r => (string?)r!["developer"] == "Alice").Sum(r => (int)r!["commits"]!));
        Assert.Equal(2, rows.Where(r => (string?)r!["developer"] == "Alice").Sum(r => (int)r!["merged"]!));
        Assert.Equal(1, rows.Where(r => (string?)r!["developer"] == "Bob").Sum(r => (int)r!["peerComments"]!));
        Assert.Equal(0, (int)developers["unverifiedIdentities"]!);
    }

    [Fact]
    public async Task AreaDeveloperModeSkipsCoverageAndInventory()
    {
        // Developer mode queries work items independently, even without PRs.
        var handler = new RoutingHandler(url => url.Contains("/git/pullrequests")
            ? StubHandler.Json("""{"value":[]}""")
            : url.Contains("/wit/wiql") ? StubHandler.Json("""{"workItems":[]}""")
            : throw new InvalidOperationException("Unexpected API request: " + url));
        var ctx = new Context(Args.Parse(["metrics", "--area", "Platform", "--project", "Platform",
            "--developers", "--format", "html"]), new Config(), new AdoClient("https://tfs", "pat", handler: handler));
        var original = Console.Out;
        using var writer = new StringWriter();
        try { Console.SetOut(writer); Assert.Equal(0, await DevelopmentMetrics.RunAsync(ctx)); }
        finally { Console.SetOut(original); }
        Assert.NotEmpty(handler.Urls);
        Assert.Contains(handler.Urls, url => url.Contains("/wit/wiql?$top=20000"));
        Assert.DoesNotContain(handler.Urls, url => url.Contains("/test/"));
        Assert.Contains("Developer contribution by month", writer.ToString());
        Assert.DoesNotContain("Tests &amp; coverage", writer.ToString());
        Assert.DoesNotContain("Pull requests in scope", writer.ToString());
    }

    [Fact]
    public async Task AreaDeveloperModeAttributesWorkItemRevisionsWithoutExportingContent()
    {
        var now = DateTimeOffset.UtcNow;
        string D(int hoursAgo) => now.AddHours(-hoursAgo).ToString("O");
        const string Alice = """{"displayName":"Alice","id":"aaaaaaaa-0000-0000-0000-000000000001","uniqueName":"alice@example.test"}""";
        const string Bob = """{"displayName":"Bob","id":"bbbbbbbb-0000-0000-0000-000000000002","uniqueName":"bob@example.test"}""";
        const string Carol = """{"displayName":"Carol","id":"cccccccc-0000-0000-0000-000000000003","uniqueName":"carol@example.test"}""";
        var revisions = $$$"""
            {"count":4,"value":[
             {"id":5,"rev":1,"fields":{"System.WorkItemType":"Bug","System.State":"Active","System.Title":"Crash",
               "System.CreatedBy":{{{Alice}}},"System.CreatedDate":"{{{D(30)}}}","System.ChangedBy":{{{Alice}}},"System.ChangedDate":"{{{D(30)}}}"}},
             {"id":5,"rev":2,"fields":{"System.WorkItemType":"Bug","System.State":"Resolved","System.Title":"Crash",
               "System.History":"private triage note","System.CreatedBy":{{{Alice}}},"System.CreatedDate":"{{{D(30)}}}",
               "System.ChangedBy":{{{Bob}}},"System.ChangedDate":"{{{D(20)}}}"}},
             {"id":5,"rev":3,"fields":{"System.WorkItemType":"Bug","System.State":"Closed","System.Title":"Crash",
               "System.CreatedBy":{{{Alice}}},"System.CreatedDate":"{{{D(30)}}}","System.ChangedBy":{{{Bob}}},"System.ChangedDate":"{{{D(10)}}}"}},
             {"id":5,"rev":4,"fields":{"System.WorkItemType":"Bug","System.State":"Closed","System.Title":"Crash","Custom.Score":"7",
               "System.CreatedBy":{{{Alice}}},"System.CreatedDate":"{{{D(30)}}}","System.ChangedBy":{{{Carol}}},"System.ChangedDate":"{{{D(5)}}}"}}]}
            """;
        var handler = new RoutingHandler(url =>
            url.Contains("/git/pullrequests") ? StubHandler.Json("""{"value":[]}""") :
            url.Contains("/wit/wiql") ? StubHandler.Json("""{"workItems":[{"id":5}]}""") :
            url.Contains("/wit/workitems/5/revisions") ? StubHandler.Json(revisions) :
            throw new InvalidOperationException("Unexpected API request: " + url));
        var ctx = new Context(Args.Parse(["metrics", "--area", "Platform", "--project", "Platform", "--months", "3",
            "--developers", "--format", "json"]), new Config(), new AdoClient("https://tfs", "pat", handler: handler));
        var original = Console.Out;
        using var writer = new StringWriter();
        try { Console.SetOut(writer); Assert.Equal(0, await DevelopmentMetrics.RunAsync(ctx)); }
        finally { Console.SetOut(original); }

        var output = writer.ToString();
        Assert.DoesNotContain("private triage note", output);
        Assert.DoesNotContain("Crash", output);
        Assert.DoesNotContain("example.test", output);
        Assert.Contains(handler.Urls, u => u.Contains("/wit/workitems/5/revisions?$top=100&$skip=0"));
        var developers = System.Text.Json.Nodes.JsonNode.Parse(output)!["developers"]!;
        Assert.True((bool)developers["workItemsCollected"]!);
        Assert.Equal(1, (int)developers["scopedWorkItems"]!);
        Assert.Equal(0, (int)developers["workItemSourcesUnavailable"]!);
        int Sum(string who, string field) => developers["yearRows"]!.AsArray()
            .Where(r => (string?)r!["developer"] == who).Sum(r => (int?)r![field] ?? 0);
        Assert.Equal(1, Sum("Alice", "workItemsCreated"));
        Assert.Equal(1, Sum("Bob", "workItemsUpdated"));
        Assert.Equal(1, Sum("Bob", "workItemComments"));
        Assert.Equal(1, Sum("Bob", "workItemsResolved"));
        Assert.Equal(1, Sum("Bob", "workItemsClosed"));
        Assert.Equal(0, Sum("Bob", "workItemsReopened"));
        Assert.Equal(2, Sum("Bob", "workItemRevisions"));
        // A revision that changes no substantive field (value comparison, not reference) is not an update.
        Assert.Equal(1, Sum("Carol", "workItemRevisions"));
        Assert.Equal(0, Sum("Carol", "workItemsUpdated"));
        Assert.Equal(0, Sum("Carol", "workItemsInteracted"));
    }

    [Fact]
    public async Task WithoutDevelopersFlagNoThreadsAreFetchedAndJsonIsUnchanged()
    {
        const string Repo = """{"id":"22222222-2222-2222-2222-222222222222","name":"backend","project":{"name":"Platform"}}""";
        var created = DateTimeOffset.UtcNow.AddHours(-2).ToString("O");
        var handler = new RoutingHandler(url => url.Contains("/commits") || url.Contains("/workitems") ? StubHandler.Json("""{"value":[]}""") :
            StubHandler.Json($$"""{"value":[{"pullRequestId":1,"title":"T","status":"active","createdBy":{"displayName":"A"},"repository":{{Repo}},"sourceRefName":"refs/heads/f","targetRefName":"refs/heads/main","creationDate":"{{created}}"}]}"""));
        var ctx = new Context(Args.Parse(["metrics", "--scope", "repository", "--repo", "backend", "--project", "Platform", "--format", "json"]),
            new Config(), new AdoClient("https://tfs", "pat", handler: handler));
        var original = Console.Out;
        using var writer = new StringWriter();
        try { Console.SetOut(writer); Assert.Equal(0, await DevelopmentMetrics.RunAsync(ctx)); }
        finally { Console.SetOut(original); }
        Assert.DoesNotContain(handler.Urls, u => u.Contains("/threads"));
        var root = System.Text.Json.Nodes.JsonNode.Parse(writer.ToString())!;
        Assert.Null(root["developers"]);
        Assert.NotNull(root["yearlyAchievements"]);
        Assert.NotNull(root["tests"]);
        Assert.Equal(1, (int)root["unlinkedPullRequests"]!);
    }
}
