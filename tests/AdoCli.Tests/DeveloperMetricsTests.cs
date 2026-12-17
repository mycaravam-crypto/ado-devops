namespace AdoCli.Tests;

using AdoCli.Api;
using AdoCli.Cli;
using Xunit;

public sealed class DeveloperMetricsTests
{
    static readonly DateTimeOffset Now = new(2026, 10, 15, 0, 0, 0, TimeSpan.Zero);
    static readonly IdentityRef Alice = new("Alice") { Id = Guid.Parse("00000000-0000-0000-0000-000000000001"), UniqueName = "alice@example.test" };
    static readonly IdentityRef Bob = new("Bob") { Id = Guid.Parse("00000000-0000-0000-0000-000000000002"), UniqueName = "bob@example.test" };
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
        var aliceSep = Assert.Single(result.Rows.Where(r => r.Developer == "Alice" && r.Month == "2026-09"));
        var aliceOct = Assert.Single(result.Rows.Where(r => r.Developer == "Alice" && r.Month == "2026-10"));
        var bobSep = Assert.Single(result.Rows.Where(r => r.Developer == "Bob" && r.Month == "2026-09"));
        var bobOct = Assert.Single(result.Rows.Where(r => r.Developer == "Bob" && r.Month == "2026-10"));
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
        var html = DevelopmentMetrics.Html(Report(a,b) with { Developers = result });
        Assert.Contains("developer-metrics", html);
        Assert.Contains("dev-month", html);
        Assert.DoesNotContain("different@example.test", html);
    }

    [Fact]
    public void HtmlEscapesContributorLabelsAndHandlesEmptyScope()
    {
        var a = Pr(1) with { CreatedBy = new IdentityRef("<script>bad</script>") };
        var summary = DeveloperMetrics.Aggregate(Report(a), [new(a,[],[])]);
        var html = DeveloperMetrics.Html(summary);
        Assert.Contains("&lt;script&gt;bad&lt;/script&gt;", html);
        Assert.DoesNotContain("<script>bad</script>", html);
        Assert.Empty(DeveloperMetrics.Aggregate(Report(), []).Rows);
    }
}
