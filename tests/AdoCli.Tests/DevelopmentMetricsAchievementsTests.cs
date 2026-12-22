namespace AdoCli.Tests;

using System.Text.Json;
using AdoCli.Api;
using AdoCli.Cli;
using Xunit;

public sealed class DevelopmentMetricsAchievementsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private static WorkItem Item(int id, string type, string date) => new(id, new()
    {
        ["System.WorkItemType"] = JsonSerializer.SerializeToElement(type),
        ["System.CreatedDate"] = JsonSerializer.SerializeToElement(date)
    });

    [Fact]
    public void CountsUniqueItemsByUtcCreationYearAndCurrentTypeAcrossAllHistory()
    {
        var first = Item(1, "User Story", "2024-01-01T00:30:00+02:00");
        var data = DevelopmentMetrics.AggregateYearlyAchievements(Now, [1, 2, 3, 4, 5, 5],
            [first, first, Item(2, "Test Case", "2023-12-31T23:59:59Z"),
             Item(3, "Bug", "2024-01-01T00:00:00Z"),
             Item(4, "user story", "2026-02-01T00:00:00Z"),
             Item(5, "Custom Request", "2026-12-17T12:00:00Z"),
             Item(99, "Task", "2026-01-01T00:00:00Z")]);

        Assert.True(data.Complete);
        Assert.Equal(5, data.ScopedItems);
        Assert.Equal(0, data.UnavailableItems);
        Assert.Equal(new[] { 2023, 2024, 2025, 2026 }, data.Years.Select(y => y.Year));
        Assert.Equal(new[] { 2, 1, 0, 2 }, data.Years.Select(y => y.WorkItemsCreated));
        Assert.Equal(1, data.Years[0].CreatedByType["User Story"]);
        Assert.Equal(1, data.Years[0].CreatedByType["Test Case"]);
        Assert.Equal(1, data.Years[1].CreatedByType["Bug"]);
        Assert.Equal(1, data.Years[3].CreatedByType["User Story"]);
        Assert.Equal(1, data.Years[3].CreatedByType["Custom Request"]);
        Assert.All(data.Years, y => Assert.Equal(y.WorkItemsCreated, y.CreatedByType.Values.Sum()));
        Assert.All(data.Years.Take(3), y => Assert.False(y.Partial));
        Assert.True(data.Years[3].Partial);
    }

    [Fact]
    public void MissingMalformedFutureAndUnscopedItemsCannotInflateCounts()
    {
        var data = DevelopmentMetrics.AggregateYearlyAchievements(Now, [1, 2, 3, 4, 5],
            [Item(1, "Task", "2026-01-01T00:00:00Z"), Item(2, "Bug", "invalid"),
             Item(3, "Test Case", "2026-12-17T12:00:01Z"), Item(4, "", "2026-01-01T00:00:00Z"),
             Item(99, "Epic", "2026-01-01T00:00:00Z")], queryComplete: false);

        Assert.False(data.Complete);
        Assert.False(data.QueryComplete);
        Assert.Equal(4, data.UnavailableItems);
        Assert.Equal(1, Assert.Single(data.Years).WorkItemsCreated);
        var html = DevelopmentMetrics.YearlyAchievementsHtml(data);
        Assert.Contains("Incomplete data", html);
        Assert.Contains("area query did not complete", html);
        Assert.Contains("4 of 5", html);
    }

    [Fact]
    public void EmptySuccessfulScopeShowsZeroForCurrentYear()
    {
        var data = DevelopmentMetrics.AggregateYearlyAchievements(Now, [], []);
        Assert.True(data.Complete);
        var year = Assert.Single(data.Years);
        Assert.Equal(2026, year.Year);
        Assert.True(year.Partial);
        Assert.Equal(0, year.WorkItemsCreated);
        Assert.Equal(0, year.CreatedByType["Test Case"]);
    }

    [Fact]
    public void HtmlAndJsonIncludeAnnualSectionOnlyWhenCollectedAndEscapeCustomTypes()
    {
        var report = DevelopmentMetrics.Aggregate("Project", "Area", 1, Now, [], 0);
        Assert.DoesNotContain("Yearly achievements", DevelopmentMetrics.Html(report));
        Assert.DoesNotContain("YearlyAchievements", JsonSerializer.Serialize(report));
        var data = DevelopmentMetrics.AggregateYearlyAchievements(Now, [1],
            [Item(1, "<script>alert(1)</script>", "2022-05-01T00:00:00Z")]);
        report = report with { YearlyAchievements = data };
        var html = DevelopmentMetrics.Html(report);
        Assert.Contains("Yearly achievements", html);
        Assert.Contains("2022", html);
        Assert.Contains("2026 (YTD)", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.Contains("Monthly pull requests", html);
        var json = JsonSerializer.Serialize(report);
        Assert.Contains("YearlyAchievements", json);
        Assert.Contains("WorkItemsCreated", json);
        Assert.Contains("CreatedByType", json);
    }

    [Fact]
    public void LocalizedAndCustomNamesNormalizeWithoutLosingRawTypes()
    {
        var classifier = new WorkItemTypeClassifier(
            [new("Renamed defect", "Microsoft.VSTS.WorkItemTypes.Bug")], "Prüffall=Test Case");
        var data = DevelopmentMetrics.AggregateYearlyAchievements(Now, [1, 2, 3, 4, 5, 6, 7],
            [Item(1, "Fehler", "2026-01-01T00:00:00Z"), Item(2, "Bug", "2026-01-01T00:00:00Z"),
             Item(3, "Aufgabe", "2026-01-01T00:00:00Z"), Item(4, "Testfall", "2026-01-01T00:00:00Z"),
             Item(5, "Prüffall", "2026-01-01T00:00:00Z"), Item(6, "Renamed defect", "2026-01-01T00:00:00Z"),
             Item(7, "Custom", "2026-01-01T00:00:00Z")], classifier: classifier);
        var row = Assert.Single(data.Years);
        Assert.Equal(7, row.WorkItemsCreated);
        Assert.Equal(3, row.CreatedByType["Bug"]);
        Assert.Equal(1, row.CreatedByType["Task"]);
        Assert.Equal(2, row.CreatedByType["Test Case"]);
        Assert.Equal(1, row.CreatedByType["Custom"]);
        Assert.DoesNotContain("Fehler", data.WorkItemTypes);
        Assert.Contains(data.ObservedTypes, type => type.RawType == "Fehler" && type.NormalizedType == "Bug");
        var html = DevelopmentMetrics.YearlyAchievementsHtml(data);
        Assert.Contains("id=\"achievement-year\"", html);
        Assert.Contains("id=\"achievement-type\"", html);
        Assert.Contains("achievement-partial", html);
        Assert.Contains("Work item type detection", html);
        Assert.Contains("data-year=\"2026\"", html);
    }

    [Fact]
    public void AnnualQueryUsesStableIdOrderWithoutChangingDefaultOrdering()
    {
        var filter = new WorkItemFilter { Everyone = true, States = ["any"], Area = "Product\\ALPHA",
            Wiql = "[System.Id] > 20000", OrderById = true };
        var query = AdoClient.Wiql(filter, true);
        Assert.Contains("[System.AreaPath] UNDER 'Product\\ALPHA'", query);
        Assert.Contains("[System.TeamProject] = @project", query);
        Assert.Contains("[System.Id] > 20000", query);
        Assert.DoesNotContain("[System.State]", query);
        Assert.DoesNotContain("[System.AssignedTo]", query);
        Assert.EndsWith("ORDER BY [System.Id] ASC", query);
        Assert.EndsWith("ORDER BY [System.ChangedDate] DESC", AdoClient.Wiql(filter with { OrderById = false }, true));
    }
}
