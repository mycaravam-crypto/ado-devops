namespace AdoCli.Cli;

/// <summary>Versioned, descriptive contribution index; not a productivity or quality measure.</summary>
public static class ContributionIndex
{
    public sealed record Dimension(string Key, string Label, double Weight);
    public sealed record Specification(string Version, string Normalization, IReadOnlyList<Dimension> Dimensions);
    public sealed record Result(string Developer, string Period, double? Index, double? Median, double? DeviationPercent);
    public static Specification Method { get; } = new("oci/v1", "weighted mean of 100 * value / selected mean; omit zero or unavailable dimensions",
        [new("merged", "Delivery", 1), new("peerPrs", "Collaboration", 1), new("workItemsInteracted", "Work items", 1)]);

    /// <summary>Calculate the default index for the supplied cohort in one period. Missing dimensions are excluded cohort-wide.</summary>
    public static IReadOnlyList<Result> Calculate(IEnumerable<DeveloperMetrics.Row> source, DeveloperMetrics.Summary coverage)
    {
        var rows = source.ToArray();
        if (rows.Length == 0) return [];
        var metrics = new (Func<DeveloperMetrics.Row, double?> Read, bool Available)[]
        {
            (row => row.Merged, true),
            (row => row.PeerPrs, coverage.DiscussionSourcesUnavailable == 0),
            (row => row.WorkItemsInteracted, coverage.WorkItemsCollected && coverage.WorkItemSourcesUnavailable == 0)
        };
        var active = metrics.Where(m => m.Available && rows.All(r => m.Read(r).HasValue))
            .Select(m => (m.Read, Mean: rows.Average(r => m.Read(r)!.Value)))
            .Where(m => m.Mean > 0).ToArray();
        var scores = rows.Select(r => active.Length == 0 ? (double?)null :
            active.Average(m => 100 * m.Read(r)!.Value / m.Mean)).ToArray();
        var values = scores.OfType<double>().Order().ToArray();
        double? median = values.Length == 0 ? null : (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
        return rows.Select((r, i) => new Result(r.Developer, r.Month, scores[i], median,
            median is > 0 && scores[i] is { } value ? 100 * (value - median.Value) / median.Value : null)).ToArray();
    }
}
