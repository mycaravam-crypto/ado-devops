namespace AdoCli.Tests;

using AdoCli.Api;
using AdoCli.Cli;
using Xunit;

public sealed class DevelopmentMetricsTests
{
    private static PullRequest Pr(int id, DateTimeOffset? opened, DateTimeOffset? closed) =>
        new(id, "Title", null, closed is null ? "active" : "completed",
            new IdentityRef("Dev"), new Repository(Guid.Empty, "repo", null, null, null, new ProjectRef("Project")),
            "refs/heads/feature", "refs/heads/main", null, null, null, opened, closed);

    [Fact]
    public void CountsOpenedAndClosedSeparatelyByCalendarMonth()
    {
        var now = new DateTimeOffset(2026, 10, 29, 10, 0, 0, TimeSpan.Zero);
        var prs = new[]
        {
            Pr(1, new DateTimeOffset(2026, 9, 29, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 10, 2, 0, 0, 0, TimeSpan.Zero)),
            Pr(2, new DateTimeOffset(2026, 10, 8, 0, 0, 0, TimeSpan.Zero), null),
            Pr(3, new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero))
        };
        var report = DevelopmentMetrics.Aggregate("Project", "Product\\ALPHA", 2, now, prs, 5);
        Assert.Equal(2, report.Opened);
        Assert.Equal(2, report.Closed);
        Assert.Equal(1, report.Timeline[0].Opened);
        Assert.Equal(1, report.Timeline[0].Closed);
        Assert.Equal(1, report.Timeline[1].Opened);
        Assert.Equal(1, report.Timeline[1].Closed);
        Assert.Equal(5, report.UnlinkedPullRequests);
    }

    [Fact]
    public void AverageExcludesMissingAndInvalidDurations()
    {
        var start = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(2, DevelopmentMetrics.AverageDays([
            Pr(1, start, start.AddDays(2)),
            Pr(2, start, start.AddDays(-1)),
            Pr(3, start, null)
        ]));
        Assert.Null(DevelopmentMetrics.AverageDays([Pr(4, start, null)]));
    }

    [Fact]
    public void HtmlEscapesAreaName()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "<script>", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var html = DevelopmentMetrics.Html(report);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("Area: <script>", html);
        Assert.Contains("Monthly pull requests", html);
    }
    [Fact]
    public void LifecycleMetricsDistinguishCompletedAbandonedAndOpen()
    {
        var now = new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero);
        var start = now.AddDays(-12);
        var merged = Pr(1, start, start.AddDays(2));
        var abandoned = Pr(2, start, start.AddDays(6)) with { Status = "abandoned" };
        var open = Pr(3, start, null);
        var result = DevelopmentMetrics.Aggregate("Project", "Area", 1, now,
            [merged, abandoned, open], 0);
        Assert.Equal(1, result.Merged);
        Assert.Equal(1, result.Abandoned);
        Assert.Equal(1, result.OpenAtEnd);
        Assert.Equal(4, result.MedianDays);
        var html = DevelopmentMetrics.Html(result);
        Assert.Contains("Interactive monthly trend", html);
        Assert.Contains("data-metric=\"opened\"", html);
        Assert.Contains("data-metric=\"duration\"", html);
    }

    [Fact]
    public void OlderActivePullRequestsRemainCandidates()
    {
        var cutoff = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero);
        var old = cutoff.AddMonths(-2);
        Assert.True(DevelopmentMetrics.IsCandidate(Pr(1, old, null), cutoff));
        Assert.False(DevelopmentMetrics.IsCandidate(
            Pr(2, old, cutoff.AddDays(-1)), cutoff));
        Assert.True(DevelopmentMetrics.IsCandidate(
            Pr(3, old, cutoff.AddDays(1)), cutoff));
    }

    [Fact]
    public void MedianHandlesOddEvenAndMissingDates()
    {
        var start = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(2, DevelopmentMetrics.MedianDays([
            Pr(1, start, start.AddDays(1)),
            Pr(2, start, start.AddDays(2)),
            Pr(3, start, start.AddDays(9))
        ]));
        Assert.Equal(3, DevelopmentMetrics.MedianDays([
            Pr(1, start, start.AddDays(2)),
            Pr(2, start, start.AddDays(4))
        ]));
        Assert.Null(DevelopmentMetrics.MedianDays([Pr(3, start, null)]));
    }

    [Fact]
    public void NoAreaMatchesExplainsUnlinkedPullRequests()
    {
        var message = DevelopmentMetrics.NoMatchesMessage("LogDB-Web", 17);
        Assert.Contains("17 candidate PR(s)", message);
        Assert.Contains("no Area Path", message);
        Assert.Contains("--scope repository", message);
        Assert.Contains("not Area Path metrics", message);
    }

    [Fact]
    public void ProgressWritesBoundedUpdatesToStderrStream()
    {
        using var writer = new StringWriter();
        var update = DevelopmentMetrics.Progress(writer, interactive: false);
        for (var done = 1; done <= 100; done++)
            update(done, 100, done / 2, 0);
        var output = writer.ToString();
        Assert.Contains("100% (100/100)", output);
        Assert.Contains("matched: 50", output);
        Assert.True(output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length <= 22);
    }

    [Fact]
    public void EmptyCandidateSetReportsCompletion()
    {
        using var writer = new StringWriter();
        DevelopmentMetrics.Progress(writer, interactive: false)(0, 0, 0, 0);
        Assert.Contains("100% (0/0)", writer.ToString());
    }

    [Theory]
    [InlineData("LogDB-Web/XXX", "LogDB-Web\\XXX")]
    [InlineData(" LogDB-Web/XXX/ ", "LogDB-Web\\XXX")]
    [InlineData("LogDB-Web\\XXX", "LogDB-Web\\XXX")]
    public void NormalizesAreaPathSeparators(string input, string expected)
    {
        Assert.Equal(expected, DevelopmentMetrics.NormalizeAreaPath(input));
        Assert.True(TestPlanProgress.InsideArea(expected + "\\Child", expected));
    }

    [Fact]
    public void DashboardShowsInteractiveLineChartAboveKpiCards()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 2,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var html = DevelopmentMetrics.Html(report);
        Assert.Contains("KPI development", html);
        Assert.Contains("<polyline", html);
        Assert.Contains("data-series=\"opened\"", html);
        Assert.Contains("data-series=\"closed\"", html);
        Assert.Contains("data-series=\"duration\"", html);
        Assert.True(html.IndexOf("top-trend", StringComparison.Ordinal) <
                    html.IndexOf("class=\"kpis\"", StringComparison.Ordinal));
    }

    [Fact]
    public void TopTrendOffersSvgSafeTogglesAndAllMonthNames()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 3,
            new DateTimeOffset(2026, 3, 15, 0, 0, 0, TimeSpan.Zero), [], 0);
        var html = DevelopmentMetrics.TopLineChart(report);
        Assert.Contains("Jan 2026", html);
        Assert.Contains(">Feb</text>", html);
        Assert.Contains(">Mar</text>", html);
        Assert.Contains("group.removeAttribute(\"hidden\")", html);
        Assert.Contains("group.setAttribute(\"hidden\", \"\")", html);
        Assert.DoesNotContain("group.hidden =", html);
        Assert.Contains("data-series=\"closed\"", html);
    }

    [Fact]
    public void MonthLabelsDoNotRequireNamedCultures()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 12,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var html = DevelopmentMetrics.TopLineChart(report);
        Assert.Contains(">Nov 2025</text>", html);
        Assert.Contains(">Jan 2026</text>", html);
        Assert.Contains(">Oct</text>", html);
        Assert.DoesNotContain("en-US", html);
    }

    [Fact]
    public void TrendChartExplainsTheSelectedSeriesAndMissingData()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 2,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var html = DevelopmentMetrics.TopLineChart(report);
        Assert.Contains("id=\"top-trend-status\"", html);
        Assert.Contains("no data for this period", html);
        Assert.Contains("labels[selected]", html);
        Assert.Contains("querySelectorAll('circle')", html);
    }

    [Fact]
    public void CommitMetricsExcludeUnavailableCountsAndKeepEntirePrInventory()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var details = new[]
        {
            new DevelopmentMetrics.PrDetail(12, "<Unsafe>", "Alice", "refs/heads/f1", "refs/heads/main", 4),
            new DevelopmentMetrics.PrDetail(13, "Fix", "Bob", "refs/heads/f2", "refs/heads/main", 2),
            new DevelopmentMetrics.PrDetail(14, "Change", "Carol", "refs/heads/f3", "refs/heads/main", null)
        };
        var enriched = DevelopmentMetrics.WithPullRequests(report, details);
        Assert.Equal(6, enriched.Commits);
        Assert.Equal(3, enriched.AverageCommitsPerPr);
        Assert.Equal(1, enriched.CommitCountUnavailable);
        Assert.Equal(3, enriched.PullRequests!.Count);
        var html = DevelopmentMetrics.Html(enriched);
        Assert.Contains("Avg commits/PR", html);
        Assert.Contains("Commits", html);
        Assert.Contains("&lt;Unsafe&gt;", html);
        Assert.DoesNotContain("<Unsafe>", html);
        Assert.Contains("refs/heads/f1", html);
        Assert.True(html.IndexOf("id=\"pr-inventory\"", StringComparison.Ordinal) >
                    html.IndexOf("Scope and definitions", StringComparison.Ordinal));
    }

    [Fact]
    public void CommitAverageIsNotReportedWhenAllCountsAreUnavailable()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var enriched = DevelopmentMetrics.WithPullRequests(report,
            [new DevelopmentMetrics.PrDetail(42, "PR", "Alice", "branch", "main", null)]);
        Assert.Null(enriched.AverageCommitsPerPr);
        Assert.Equal(1, enriched.CommitCountUnavailable);
    }

    [Fact]
    public void InventoryDisplaysApproversAndClosureIdentity()
    {
        var pr = Pr(42, new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 10, 2, 0, 0, 0, TimeSpan.Zero)) with
        {
            Reviewers = [new Reviewer("Alice", 10), new Reviewer("Bob", 5), new Reviewer("Charlie", -10)],
            ClosedBy = new IdentityRef("Release Manager")
        };
        var detail = DevelopmentMetrics.Detail(pr, 3);
        Assert.Equal("Alice, Bob", detail.ApprovedBy);
        Assert.Equal("Release Manager", detail.ClosedBy);
        var report = DevelopmentMetrics.WithPullRequests(
            DevelopmentMetrics.Aggregate("Project", "Area", 1,
                new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [pr], 0), [detail]);
        var html = DevelopmentMetrics.PrInventoryHtml(report);
        Assert.Contains("Approved by", html);
        Assert.Contains("Closed by", html);
        Assert.Contains("Alice, Bob", html);
        Assert.Contains("Release Manager", html);
        Assert.DoesNotContain("Charlie", html);
    }

    [Fact]
    public void PrInventoryIncludesDocWizzStyleTableControls()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var html = DevelopmentMetrics.PrInventoryHtml(report);
        Assert.Contains("id=\"pr-table-filter\"", html);
        Assert.Contains("id=\"pr-table-size\"", html);
        Assert.Contains("id=\"pr-table-prev\"", html);
        Assert.Contains("id=\"pr-table-next\"", html);
        Assert.Contains("aria-sort", html);
        Assert.Contains("sortColumn === 0", html);
        Assert.Contains("filter.addEventListener('input'", html);
    }

    [Fact]
    public void DashboardRendersAreaTestCoverageSnapshot()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0)
            with { Tests = new DevelopmentMetrics.TestMetrics(10, 3, 7, 24, 4, 2) };
        var html = DevelopmentMetrics.Html(report);
        Assert.Contains("Tests &amp; coverage", html);
        Assert.Contains("Story test traceability", html);
        Assert.Contains("70%", html);
        Assert.Contains("3 without", html);
        Assert.Contains("Test plan assignment", html);
        Assert.Contains("2 outside plans", html);
        Assert.Contains("test links and plan assignments are not limited", html);
        Assert.True(html.IndexOf("Tests &amp; coverage", StringComparison.Ordinal) <
            html.IndexOf("Monthly pull requests", StringComparison.Ordinal));
    }

    [Fact]
    public void LinkedTestCasesAreDetectedWithoutCheckingTheirAreaPath()
    {
        var story = new WorkItem(100, []) {
            Relations = [
                new WorkItemRelation("Microsoft.VSTS.Common.TestedBy-Forward",
                    "https://dev.azure.com/example/_apis/wit/workItems/601"),
                new WorkItemRelation("Microsoft.VSTS.Common.TestedBy-Reverse",
                    "https://dev.azure.com/example/_apis/wit/workItems/602"),
                new WorkItemRelation("System.LinkTypes.Hierarchy-Forward",
                    "https://dev.azure.com/example/_apis/wit/workItems/999")
            ]
        };
        Assert.Equal([601, 602], DevelopmentMetrics.LinkedTestCaseIds(story).Order().ToArray());
        Assert.Empty(DevelopmentMetrics.LinkedTestCaseIds(new WorkItem(101, [])));
    }


    [Fact]
    public void StageProgressThrottlesRedirectedOutputAndReportsEmptyStages()
    {
        using var writer = new StringWriter();
        var progress = DevelopmentMetrics.StageProgress(writer, false);
        for (var i = 0; i <= 100; i++) progress("Commit counts", i, 100);
        progress("Story links", 0, 0);
        progress("Test plans", 0, 2);
        progress("Test plans", 1, 2);
        progress("Test plans", 2, 2);
        var output = writer.ToString();
        Assert.Contains("Commit counts: [####################] 100% (100/100)", output);
        Assert.Contains("Story links: [####################] 100% (0/0)", output);
        Assert.Contains("Test plans: [##########----------]  50% (1/2)", output);
        Assert.Equal(21, output.Split('\n').Count(line => line.StartsWith("Commit counts:")));
        Assert.DoesNotContain("\r", output.Replace("\r\n", "\n"));
    }

    [Fact]
    public void StageProgressRefreshesInteractiveLineAndTerminatesOnCompletion()
    {
        using var writer = new StringWriter();
        var progress = DevelopmentMetrics.StageProgress(writer, true);
        progress("Commit counts", 0, 2);
        progress("Commit counts", 1, 2);
        progress("Commit counts", 2, 2);
        Assert.Equal(3, writer.ToString().Count(c => c == '\r'));
        Assert.EndsWith("100% (2/2)\n", writer.ToString());
    }

    [Fact]
    public void StageProgressTerminatesUnfinishedInteractiveLineBeforeNextStage()
    {
        using var writer = new StringWriter();
        var progress = DevelopmentMetrics.StageProgress(writer, true);
        progress("Story links", 1, 4);
        progress("Test plans", 0, 0);
        var lines = writer.ToString().Split('\n');
        Assert.StartsWith("\rStory links:", lines[0]);
        Assert.StartsWith("\rTest plans:", lines[1]);
        Assert.Equal("", lines[2]);
    }

    [Fact]
    public void MonthFilterUsesUtcEventMonthsAndPreservesJsonContract()
    {
        var opened = new DateTimeOffset(2026, 10, 1, 0, 30, 0, TimeSpan.FromHours(2));
        var closed = new DateTimeOffset(2026, 11, 1, 0, 30, 0, TimeSpan.FromHours(2));
        var pr = Pr(1, opened, closed);
        var detail = DevelopmentMetrics.Detail(pr, 1);
        Assert.Equal("2026-09", detail.OpenedMonth);
        Assert.Equal("2026-10", detail.ClosedMonth);
        Assert.True(detail.HasValidDuration);
        Assert.False(DevelopmentMetrics.Detail(Pr(2, opened, null), 1).HasValidDuration);
        Assert.False(DevelopmentMetrics.Detail(Pr(3, closed, opened), 1).HasValidDuration);
        var json = System.Text.Json.JsonSerializer.Serialize(detail);
        Assert.DoesNotContain("OpenedMonth", json);
        Assert.DoesNotContain("ClosedMonth", json);
        Assert.DoesNotContain("HasValidDuration", json);
        var report = DevelopmentMetrics.WithPullRequests(
            DevelopmentMetrics.Aggregate("Project", "Area", 2, closed, [pr], 0), [detail]);
        var html = DevelopmentMetrics.Html(report);
        Assert.Contains("data-opened-month=\"2026-09\"", html);
        Assert.Contains("data-closed-month=\"2026-10\"", html);
        Assert.Contains("data-valid-duration=\"true\"", html);
        Assert.Contains("id=\"metric-reset\"", html);
        Assert.Contains("aria-pressed=\"false\" data-period=\"2026-09\"", html);
        Assert.Contains("selected.has(period)", html);
        Assert.Contains("selected.delete(period)", html);
        Assert.Contains("selected.clear()", html);
        Assert.Contains("selectedMonths.size === 0", html);
        Assert.Contains("matchesMonth && row.textContent", html);
        Assert.Contains("new CustomEvent('metric-month-filter'", html);
        Assert.Contains("document.addEventListener('metric-month-filter'", html);
    }

    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(0, 10, 0.0)]
    [InlineData(12, 10, 120.0)]
    [InlineData(3, 4, 75.0)]
    public void RatiosHandleEmptyAndUnequalVolumes(int numerator, int denominator, double? expected)
    {
        Assert.Equal(expected, DevelopmentMetrics.Ratio(numerator, denominator));
    }

    [Fact]
    public void SmarterDashboardShowsRatiosAndTraceabilityWithoutClaimingExecutionCoverage()
    {
        var now = new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero);
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1, now, [], 0) with
        {
            Opened = 485, Closed = 473, Merged = 453, Abandoned = 20,
            AverageDays = 12.5, MedianDays = 3, OpenAtEnd = 23,
            Tests = new DevelopmentMetrics.TestMetrics(555, 314, 241, 653, 1, 51)
        };
        var html = DevelopmentMetrics.Html(report);
        Assert.Contains("closed / opened: 97.5%", html);
        Assert.Contains("95.8% of closed PRs", html);
        Assert.Contains("4.2% of closed PRs", html);
        Assert.Contains("+12 since period start", html);
        Assert.Contains("12 more PRs were opened than closed", html);
        Assert.Contains("Average closure time is 4.2× the median", html);
        Assert.Contains("43.4%", html);
        Assert.Contains("92.2%", html);
        Assert.Contains("56.6% of user stories", html);
        Assert.Contains("not execution or code coverage", html);
        Assert.Contains("Closed / opened", html);
        Assert.DoesNotContain("Closure ratio", html);
        Assert.Contains("Median days", html);
    }

    [Fact]
    public void MonthlyMedianUsesValidClosuresAndEmptyMonthsHaveNoMedian()
    {
        var now = new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero);
        var start = now.AddDays(-15);
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 2, now,
            [Pr(1, start, start.AddDays(1)), Pr(2, start, start.AddDays(5)),
             Pr(3, start, start.AddDays(-1))], 0);
        Assert.Null(report.Timeline[0].MedianDays);
        Assert.Equal(3, report.Timeline[1].MedianDays);
        var html = DevelopmentMetrics.Html(report with { Tests = new(0, 0, 0, 0, 0, 0) });
        Assert.Contains("n/a", html);
        Assert.DoesNotContain("NaN", html);
        Assert.DoesNotContain("Infinity", html);
    }

    [Fact]
    public void SkewNoteOnlyAppearsWhenAverageIsWellAboveMedian()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        Assert.DoesNotContain("long-running PRs",
            DevelopmentMetrics.Html(report with { AverageDays = 4, MedianDays = 3 }));
        Assert.Contains("Average closure time is 2× the median",
            DevelopmentMetrics.Html(report with { AverageDays = 6, MedianDays = 3 }));
    }

    [Theory]
    [InlineData(1, 0, "1 more PR was opened than closed")]
    [InlineData(0, 1, "1 more PR was closed than opened; the backlog shrank")]
    [InlineData(3, 1, "2 more PRs were opened than closed")]
    [InlineData(2, 2, "Opening and closure volumes were equal")]
    public void NetChangeSummaryUsesCorrectNumber(int opened, int closed, string expected)
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0) with { Opened = opened, Closed = closed };
        Assert.Contains(expected, DevelopmentMetrics.Html(report));
    }

    [Fact]
    public void MonthContainingReportTimeIsMarkedPartial()
    {
        var now = new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero);
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 2, now, [], 0);
        Assert.False(report.Timeline[0].Partial);
        Assert.True(report.Timeline[1].Partial);
        var html = DevelopmentMetrics.Html(report);
        Assert.Contains("<td>2026-10 (partial)</td>", html);
        Assert.Contains("<td>2026-09</td>", html);
        Assert.Contains("Totals include 2026-10, which is still in progress.", html);
    }

    [Fact]
    public void DaysOpenCoversClosedOpenAndInvalidPrs()
    {
        var created = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        var asOf = created.AddDays(10);
        var closed = DevelopmentMetrics.Detail(Pr(1, created, created.AddHours(36)), 1, asOf);
        var open = DevelopmentMetrics.Detail(Pr(2, created, null), 1, asOf);
        var invalid = DevelopmentMetrics.Detail(Pr(3, created, created.AddDays(-1)), 1, asOf);
        var noClock = DevelopmentMetrics.Detail(Pr(4, created, null), 1);
        Assert.Equal(1.5, closed.DaysOpen);
        Assert.False(closed.StillOpen);
        Assert.Equal(10, open.DaysOpen);
        Assert.True(open.StillOpen);
        Assert.Null(invalid.DaysOpen);
        Assert.Null(noClock.DaysOpen);
        Assert.False(noClock.StillOpen);

        var report = DevelopmentMetrics.WithPullRequests(
            DevelopmentMetrics.Aggregate("Project", "Area", 1, asOf, [], 0), [closed, open, invalid]);
        var html = DevelopmentMetrics.PrInventoryHtml(report);
        Assert.Contains("<th>Days open</th>", html);
        Assert.Contains("<td data-sort=\"1.5\">1.5</td>", html);
        Assert.Contains("<td data-sort=\"10\">10 (still open)</td>", html);
        Assert.Contains("<td data-sort=\"\">—</td>", html);
        Assert.Contains("'sort' in leftCell.dataset", html);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" \t\r\n", false)]
    [InlineData("<p><br></p><div>&nbsp;&#160;</div>", false)]
    [InlineData("<div>&#8203;</div>", false)]
    [InlineData("<!-- hidden --><style>p { color: red; }</style>", false)]
    [InlineData("<script>hidden</script>", false)]
    [InlineData("<img src=\"\">", false)]
    [InlineData("Given a valid request", true)]
    [InlineData("<ul><li>Return a confirmation</li></ul>", true)]
    [InlineData("&lt;required&gt;", true)]
    [InlineData("<img src=\"https://example.invalid/criteria.png\">", true)]
    public void AcceptanceCriteriaDistinguishContentFromEmptyHtml(string? value, bool expected)
    {
        var story = new WorkItem(1, new()
        {
            ["Microsoft.VSTS.Common.AcceptanceCriteria"] =
                System.Text.Json.JsonSerializer.SerializeToElement(value)
        });
        Assert.Equal(expected, DevelopmentMetrics.HasAcceptanceCriteria(story));
    }

    [Fact]
    public void MissingAcceptanceCriteriaFieldIsEmpty()
    {
        Assert.False(DevelopmentMetrics.HasAcceptanceCriteria(new WorkItem(1, [])));
    }

    [Fact]
    public void DashboardShowsAcceptanceCriteriaCountsAndCombinedGap()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0) with
        {
            Tests = new DevelopmentMetrics.TestMetrics(555, 314, 241, 653, 1, 51, 420, 135, 80)
        };
        var html = DevelopmentMetrics.Html(report);
        Assert.Contains("Acceptance criteria present", html);
        Assert.Contains("75.7%", html);
        Assert.Contains("420 stories with acceptance criteria", html);
        Assert.Contains("135 without", html);
        Assert.Contains("24.3% of user stories lack acceptance criteria", html);
        Assert.Contains("80 lack both acceptance criteria and explicit test case links", html);
        Assert.Contains("not the quality or testability", html);
        var json = System.Text.Json.JsonSerializer.Serialize(report.Tests);
        Assert.Contains("\"StoriesWithAcceptanceCriteria\":420", json);
        Assert.Contains("\"StoriesWithoutAcceptanceCriteria\":135", json);
        Assert.Contains("\"StoriesWithoutAcceptanceCriteriaAndTests\":80", json);
    }

    [Fact]
    public void AcceptanceCriteriaCoverageHandlesEmptyAndUnavailableSnapshots()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var empty = DevelopmentMetrics.Html(report with { Tests = new(0, 0, 0, 0, 0, 0, 0, 0, 0) });
        Assert.Contains("Acceptance criteria present", empty);
        Assert.Contains("n/a", empty);
        Assert.DoesNotContain("NaN", empty);
        Assert.DoesNotContain("Infinity", empty);
        var unknown = DevelopmentMetrics.Html(report with { Tests = new(1, 1, 0, 0, 0, 0) });
        Assert.DoesNotContain("Acceptance criteria present", unknown);
    }

    [Fact]
    public void AcceptanceCriteriaInsightIsOmittedWhenEveryStoryHasCriteria()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var html = DevelopmentMetrics.Html(report with { Tests = new(4, 0, 4, 4, 1, 0, 4, 0, 0) });
        Assert.Contains("Acceptance criteria present", html);
        Assert.DoesNotContain("lack acceptance criteria", html);
        Assert.DoesNotContain("lack both", html);
    }

    [Fact]
    public void SingleStoryMissingBothUsesSingularAndIsListed()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0);
        var html = DevelopmentMetrics.Html(report with
        {
            Tests = new(4, 1, 3, 3, 1, 0, 2, 2, 1, [new(42, "<Checkout> flow")])
        });
        Assert.Contains("1 lacks both acceptance criteria", html);
        Assert.Contains("Stories missing both (1)", html);
        Assert.Contains("<li>#42 &lt;Checkout&gt; flow</li>", html);
        Assert.DoesNotContain("<Checkout>", html);
        Assert.DoesNotContain("not apply", html);
    }

    [Fact]
    public void StoryGapListIsCappedInHtmlButCompleteInJson()
    {
        var gaps = Enumerable.Range(1, DevelopmentMetrics.StoryGapDisplayLimit + 5)
            .Select(id => new DevelopmentMetrics.StoryGap(id, "Story " + id)).Reverse().ToList();
        var tests = new DevelopmentMetrics.TestMetrics(gaps.Count, gaps.Count, 0, 0, 0, 0, 0, gaps.Count, gaps.Count, gaps);
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1,
            new DateTimeOffset(2026, 10, 29, 0, 0, 0, TimeSpan.Zero), [], 0) with { Tests = tests };
        var html = DevelopmentMetrics.Html(report);
        Assert.Contains("<li>#1 Story 1</li>", html);
        Assert.Contains($"<li>#{DevelopmentMetrics.StoryGapDisplayLimit} Story", html);
        Assert.DoesNotContain($"<li>#{DevelopmentMetrics.StoryGapDisplayLimit + 1} Story", html);
        Assert.Contains("5 more not shown; the JSON output lists every story.", html);
        Assert.Contains("No story has a value in the Acceptance Criteria field", html);
        var json = System.Text.Json.JsonSerializer.Serialize(tests);
        Assert.Contains($"\"Id\":{gaps.Count}", json);
    }

    [Theory]
    [InlineData(true, true, "review-coverage")]
    [InlineData(true, false, "design-candidate")]
    [InlineData(false, true, "missing-criteria")]
    [InlineData(false, false, "missing-both")]
    public void StoryReadinessClassifiesAllFourGroups(bool criteria, bool tests, string category)
    {
        var story = new WorkItem(42, new()
        {
            ["System.Title"] = System.Text.Json.JsonSerializer.SerializeToElement("Export"),
            ["System.State"] = System.Text.Json.JsonSerializer.SerializeToElement("Active"),
            ["Microsoft.VSTS.Common.AcceptanceCriteria"] = System.Text.Json.JsonSerializer.SerializeToElement(
                criteria ? "<ul><li>CSV contains headers</li><li>Only matching records</li></ul>" : "<p>&nbsp;</p>")
        });
        var result = DevelopmentMetrics.DescribeStory(story, tests ? [7, 7] : [], "https://dev.azure.com/org");
        Assert.Equal(category, result.Category);
        Assert.Equal(criteria, result.HasCriteria);
        Assert.Equal(tests ? 1 : 0, result.LinkedTests.Count);
        Assert.Equal(criteria && !tests ? 2 : 0, result.VerificationObjectives.Count);
        Assert.Equal("https://dev.azure.com/org/_workitems/edit/42", result.Url);
        if (tests) Assert.Equal("https://dev.azure.com/org/_workitems/edit/7", result.LinkedTests[0].Url);
    }

    [Theory]
    [InlineData("https://dev.azure.com/org/", "https://dev.azure.com/org/_workitems/edit/42")]
    [InlineData("https://tfs.example.invalid/tfs/Collection", "https://tfs.example.invalid/tfs/Collection/_workitems/edit/42")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("https://user:secret@example.invalid", null)]
    [InlineData("https://example.invalid?token=secret", null)]
    public void WorkItemLinksUseSafeCollectionUrls(string server, string? expected)
    {
        Assert.Equal(expected, DevelopmentMetrics.WorkItemWebUrl(server, 42));
    }

    [Fact]
    public void StoryInventoryRendersSafeLinksCriteriaAndFilters()
    {
        var story = new WorkItem(42, new()
        {
            ["System.Title"] = System.Text.Json.JsonSerializer.SerializeToElement("<Unsafe>"),
            ["System.State"] = System.Text.Json.JsonSerializer.SerializeToElement("Active"),
            ["Microsoft.VSTS.Common.AcceptanceCriteria"] = System.Text.Json.JsonSerializer.SerializeToElement(
                "<p>Return &lt;value&gt;</p><script>alert(1)</script>")
        });
        var candidate = DevelopmentMetrics.DescribeStory(story, [], "https://dev.azure.com/org");
        var linked = DevelopmentMetrics.DescribeStory(story with { Id = 43 }, [99], "https://dev.azure.com/org");
        var html = DevelopmentMetrics.StoryInventoryHtml([candidate, linked]);
        Assert.Contains("1 / 1", html);
        Assert.Contains("100%", html);
        Assert.Contains("https://dev.azure.com/org/_workitems/edit/42", html);
        Assert.Contains("https://dev.azure.com/org/_workitems/edit/99", html);
        Assert.Contains("rel=\"noopener noreferrer\"", html);
        Assert.Contains("&lt;Unsafe&gt;", html);
        Assert.Contains("Return &lt;value&gt;", html);
        Assert.DoesNotContain("alert(1)", html);
        Assert.Contains("id=\"story-search\"", html);
        Assert.Contains("id=\"story-state\"", html);
        Assert.Contains("data-category=\"design-candidate\"", html);
        Assert.Contains("Candidate verification objectives", html);
        Assert.Contains("not generated or validated test cases", html);
        var json = System.Text.Json.JsonSerializer.Serialize(candidate);
        Assert.Contains("\"VerificationObjectives\"", json);
        Assert.Contains("\"Category\":\"design-candidate\"", json);
    }

    private static WorkItem StoryWithCriteria(int id, string criteria) => new(id, new()
    {
        ["System.Title"] = System.Text.Json.JsonSerializer.SerializeToElement("Story " + id),
        ["System.State"] = System.Text.Json.JsonSerializer.SerializeToElement("Active"),
        ["Microsoft.VSTS.Common.AcceptanceCriteria"] = System.Text.Json.JsonSerializer.SerializeToElement(criteria)
    });

    [Fact]
    public void CriteriaTableCellsAndBlockElementsStaySeparate()
    {
        var story = StoryWithCriteria(1,
            "<table><tr><th>Given</th><th>Then</th></tr><tr><td>a cart</td><td>a total</td></tr></table>" +
            "<blockquote>Quoted rule</blockquote><pre>Exact output</pre>");
        var result = DevelopmentMetrics.DescribeStory(story, [], "https://dev.azure.com/org");
        Assert.Equal(["Given\tThen", "a cart\ta total", "Quoted rule", "Exact output"], result.VerificationObjectives);
    }

    [Fact]
    public void StoryInventoryShowsEmptyStateAndIsOmittedWithoutStories()
    {
        Assert.Equal("", DevelopmentMetrics.StoryInventoryHtml([]));
        var reviewed = DevelopmentMetrics.DescribeStory(StoryWithCriteria(1, "Works"), [5], "https://dev.azure.com/org");
        var html = DevelopmentMetrics.StoryInventoryHtml([reviewed]);
        Assert.Contains("id=\"story-empty\" class=\"muted\" hidden", html);
        Assert.Contains("getElementById('story-empty').hidden = visible !== 0", html);
        Assert.Contains("<th aria-sort=\"ascending\"><button type=\"button\" data-sort=\"id\">", html);
    }
}
