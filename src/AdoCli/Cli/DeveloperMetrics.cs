namespace AdoCli.Cli;

using System.Globalization;
using AdoCli.Api;

/// <summary>Observed contribution events in the existing report's PR scope, not a productivity score.</summary>
public static partial class DeveloperMetrics
{
    public sealed record Input(PullRequest Pr, IReadOnlyList<Commit>? Commits, IReadOnlyList<PrThread>? Threads);
    public sealed record Row(string Developer, string Month, bool Partial, int Opened, int Merged,
        int Abandoned, int Commits, int Comments, int PeerComments, int PeerPrs, double? MedianMergeDays)
    {
        public int? WorkItemsCreated { get; init; }
        public int? WorkItemsUpdated { get; init; }
        public int? WorkItemComments { get; init; }
        public int? WorkItemsInteracted { get; init; }
        public int? WorkItemsResolved { get; init; }
        public int? WorkItemsClosed { get; init; }
        public int? WorkItemsReopened { get; init; }
        public int? WorkItemRevisions { get; init; }
    }
    public sealed record Summary(IReadOnlyList<Row> Rows, int ScopedPrs, int CommitSourcesUnavailable,
        int DiscussionSourcesUnavailable, int UnattributedEvents, int UnverifiedIdentities)
    {
        public IReadOnlyList<Row> YearRows { get; init; } = [];
        public int WorkItemSourcesUnavailable { get; init; }
        public int ScopedWorkItems { get; init; }
        public bool WorkItemsCollected { get; init; }
        public string WorkItemScope { get; init; } = "not collected";
        public string[] WorkItemTypes { get; init; } = [];
        public string[] ResolvedStates { get; init; } = [];
        public string[] ClosedStates { get; init; } = [];
        public ContributionIndex.Specification IndexMethod { get; init; } = ContributionIndex.Method;
        public IReadOnlyList<ContributionIndex.Result> DefaultIndices { get; init; } = [];
    }
    public sealed record Dashboard(string Format, string Project, string Area, DateTimeOffset GeneratedAt,
        int Months, int UnlinkedPullRequests, IReadOnlyList<Period> Timeline, Summary Developers);
    public sealed record Period(string Month, bool Partial);
    /// <summary>A calendar year of the report window; <paramref name="InProgress"/> marks a year that ends with the current, incomplete month.</summary>
    public sealed record YearPeriod(string Year, int ObservedMonths, bool Partial, string FirstMonth, string LastMonth,
        bool InProgress = false)
    {
        /// <summary>Months of the year that are in the window and finished.</summary>
        public int CompleteMonths => ObservedMonths - (InProgress ? 1 : 0);

        /// <summary>"full year", "partial: 10/12 months" or "partial: 11/12 complete months + current month".</summary>
        public string Describe() => !Partial ? "full year"
            : InProgress ? $"partial: {CompleteMonths}/12 complete months + current month"
            : $"partial: {ObservedMonths}/12 months";
    }

    public static IReadOnlyList<YearPeriod> Years(IReadOnlyList<Period> timeline) =>
        timeline.GroupBy(m => m.Month[..4]).OrderBy(g => g.Key)
            .Select(g => new YearPeriod(g.Key, g.Count(), g.Count() != 12 || g.Any(m => m.Partial),
                g.Min(m => m.Month)!, g.Max(m => m.Month)!, g.Any(m => m.Partial))).ToArray();

    public static Dashboard CreateDashboard(DevelopmentMetrics.Report report, IEnumerable<Input> source, WorkItemContributionMetrics.Collection? workItems = null) =>
        new("ado.developer-metrics/v1", report.Project, report.Area, report.GeneratedAt, report.Months,
            report.UnlinkedPullRequests, report.Timeline.Select(m => new Period(m.Period, m.Partial)).ToArray(),
            Aggregate(report, source, workItems));

    sealed class Bucket
    {
        public int Opened, Merged, Abandoned, Commits, Comments, PeerComments;
        public HashSet<(Guid, int)> PeerPrs { get; } = [];
        public List<PullRequest> MergedPrs { get; } = [];
        public List<WorkItemContributionMetrics.Event> WorkItems { get; } = [];
    }

    public static Summary Aggregate(DevelopmentMetrics.Report report, IEnumerable<Input> source, WorkItemContributionMetrics.Collection? workItems = null)
    {
        var inputs = source.DistinctBy(x => (x.Pr.Repository.Id, x.Pr.PullRequestId)).ToArray();
        var months = report.Timeline.ToDictionary(m => m.Period);
        var end = report.GeneratedAt.ToUniversalTime();
        var people = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var unverified = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aliases = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var buckets = new Dictionary<(string Person, string Month), Bucket>();
        int unattributed = 0;

        static string Month(DateTimeOffset date) => date.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        bool InWindow(DateTimeOffset? date) => date is { } d && d <= end && months.ContainsKey(Month(d));
        static string Clean(string? value) => (value ?? "").Trim().ToLowerInvariant();
        static string IdentityKey(IdentityRef? identity)
        {
            if (identity is null) return "";
            if (Clean(identity.Id) is { Length: > 0 } id && id != Guid.Empty.ToString()) return "ado:" + id;
            if (Clean(identity.UniqueName) is { Length: > 0 } unique) return "identity:" + unique;
            return Clean(identity.DisplayName) is { Length: > 0 } name ? "unverified-name:" + name : "";
        }

        // Match Git email only against an unambiguous exact ADO unique name.
        var identities = inputs.Select(x => (IdentityRef?)x.Pr.CreatedBy)
            .Concat(inputs.SelectMany(x => x.Threads ?? [])
                .Where(t => !t.IsDeleted).SelectMany(t => t.Comments ?? [])
                .Where(c => !c.IsDeleted && string.Equals(c.CommentType, "text", StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Author)).Concat((workItems?.Events ?? []).Select(e => e.Author)).OfType<IdentityRef>().ToArray();
        foreach (var identity in identities)
        {
            var key = IdentityKey(identity);
            var alias = Clean(identity.UniqueName);
            if (key.Length == 0 || alias.Length == 0) continue;
            if (!aliases.TryGetValue(alias, out var keys)) aliases[alias] = keys = new(StringComparer.OrdinalIgnoreCase);
            keys.Add(key);
        }

        string Canonical(IdentityRef? identity)
        {
            var key = IdentityKey(identity);
            if (identity is not null && key.StartsWith("identity:", StringComparison.Ordinal)
                && aliases.TryGetValue(Clean(identity.UniqueName), out var candidates))
            {
                var ids = candidates.Where(k => k.StartsWith("ado:", StringComparison.Ordinal)).ToArray();
                if (ids.Length == 1) key = ids[0];
            }
            return key;
        }

        // ADO display name per canonical identity, so Git commits joined by email show the ADO name.
        var adoNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var identity in identities)
            if (Canonical(identity) is { Length: > 0 } key && !string.IsNullOrWhiteSpace(identity.DisplayName))
                adoNames.TryAdd(key, identity.DisplayName);

        void Register(string key, string? name, bool uncertain)
        {
            if (!people.ContainsKey(key))
                people[key] = string.IsNullOrWhiteSpace(name) ? "Unnamed contributor" : name.Trim();
            if (uncertain) unverified.Add(key);
        }

        Bucket? Event(string key, string? name, DateTimeOffset? date, bool uncertain)
        {
            if (date is null) { unattributed++; return null; }
            if (!InWindow(date)) return null;
            if (key.Length == 0) { unattributed++; return null; }
            Register(key, name, uncertain);
            var id = (key, Month(date.Value));
            if (!buckets.TryGetValue(id, out var bucket)) buckets[id] = bucket = new();
            return bucket;
        }

        var seenCommits = new HashSet<(Guid, string)>();
        var seenComments = new HashSet<(Guid, int, int, int)>();
        foreach (var input in inputs)
        {
            var pr = input.Pr;
            // CreatedBy is non-nullable in the model, but JSON deserialization does not enforce it.
            var author = Canonical(pr.CreatedBy);
            bool authorUnverified = author.StartsWith("unverified-", StringComparison.Ordinal);
            if (Event(author, pr.CreatedBy?.DisplayName, pr.CreationDate, authorUnverified) is { } opened)
                opened.Opened++;
            if (pr.Status.Equals("completed", StringComparison.OrdinalIgnoreCase) ||
                pr.Status.Equals("abandoned", StringComparison.OrdinalIgnoreCase))
            {
                if (Event(author, pr.CreatedBy?.DisplayName, pr.ClosedDate, authorUnverified) is { } closed)
                {
                    if (pr.Status.Equals("completed", StringComparison.OrdinalIgnoreCase))
                    {
                        closed.Merged++;
                        closed.MergedPrs.Add(pr);
                    }
                    else closed.Abandoned++;
                }
            }

            foreach (var commit in input.Commits ?? [])
            {
                if (string.IsNullOrWhiteSpace(commit.CommitId)) { unattributed++; continue; }
                if (!seenCommits.Add((pr.Repository.Id, Clean(commit.CommitId)))) continue;
                if (commit.Author is not { } git || git.Date == default) { unattributed++; continue; }
                var email = Clean(git.Email);
                var key = "";
                string name = git.Name;
                bool uncertain = true;
                if (email.Length > 0)
                {
                    if (aliases.TryGetValue(email, out var candidates))
                    {
                        var ids = candidates.Where(k => k.StartsWith("ado:", StringComparison.Ordinal)).ToArray();
                        if (ids.Length == 1) key = ids[0];
                        else if (candidates.Count == 1) key = candidates.Single();
                    }
                    if (key.Length > 0)
                    {
                        uncertain = false;
                        name = adoNames.GetValueOrDefault(key, name);
                    }
                    else key = "git:" + email;
                }
                // Do not silently join Git authors to ADO identities by display name.
                var date = new DateTimeOffset(git.Date.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(git.Date, DateTimeKind.Utc) : git.Date);
                if (Event(key, name, date, uncertain) is { } bucket) bucket.Commits++;
            }

            foreach (var thread in input.Threads ?? [])
            {
                if (thread.IsDeleted) continue;
                foreach (var comment in thread.Comments ?? [])
                {
                    if (comment.IsDeleted || !string.Equals(comment.CommentType, "text", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seenComments.Add((pr.Repository.Id, pr.PullRequestId, thread.Id, comment.Id))) continue;
                    var key = Canonical(comment.Author);
                    if (Event(key, comment.Author?.DisplayName, comment.PublishedDate,
                        key.StartsWith("unverified-", StringComparison.Ordinal)) is not { } bucket) continue;
                    bucket.Comments++;
                    if (author.Length > 0 && !string.Equals(author, key, StringComparison.OrdinalIgnoreCase))
                    {
                        bucket.PeerComments++;
                        bucket.PeerPrs.Add((pr.Repository.Id, pr.PullRequestId));
                    }
                }
            }
        }

        foreach (var e in workItems?.Events ?? [])
        {
            var key = Canonical(e.Author);
            Event(key, e.Author?.DisplayName, e.Date, key.StartsWith("unverified-", StringComparison.Ordinal))?.WorkItems.Add(e);
        }

        // Display labels never expose ADO identifiers or Git email addresses; disambiguate equal names.
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var person in people.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            var label = person.Value + (unverified.Contains(person.Key) ? " (unverified identity)" : "");
            var unique = label;
            for (var i = 2; !used.Add(unique); i++) unique = label + " #" + i;
            labels[person.Key] = unique;
        }

        var rows = new List<Row>();
        foreach (var person in labels.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase))
        foreach (var month in report.Timeline)
        {
            var b = buckets.GetValueOrDefault((person.Key, month.Period)) ?? new Bucket();
            var median = DevelopmentMetrics.MedianDays(b.MergedPrs);
            rows.Add(WithWorkItems(new(person.Value, month.Period, month.Partial, b.Opened, b.Merged, b.Abandoned,
                b.Commits, b.Comments, b.PeerComments, b.PeerPrs.Count, median), b.WorkItems, workItems));
        }
        // Annual rows use original event buckets, not rounded monthly medians or
        // summed monthly distinct counts. No PR IDs or raw duration samples leave the aggregator.
        var yearRows = new List<Row>();
        var years = Years(report.Timeline.Select(m => new Period(m.Period, m.Partial)).ToArray());
        foreach (var person in labels.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase))
        foreach (var year in years)
        {
            var observed = report.Timeline.Where(m => m.Period.StartsWith(year.Year, StringComparison.Ordinal))
                .Select(m => buckets.GetValueOrDefault((person.Key, m.Period))).OfType<Bucket>().ToArray();
            yearRows.Add(WithWorkItems(new(person.Value, year.Year, year.Partial,
                observed.Sum(b => b.Opened), observed.Sum(b => b.Merged), observed.Sum(b => b.Abandoned),
                observed.Sum(b => b.Commits), observed.Sum(b => b.Comments), observed.Sum(b => b.PeerComments),
                observed.SelectMany(b => b.PeerPrs).Distinct().Count(),
                DevelopmentMetrics.MedianDays(observed.SelectMany(b => b.MergedPrs))), observed.SelectMany(b => b.WorkItems), workItems));
        }
        var discussionMissing = inputs.Count(i => i.Threads is null);
        var summary = new Summary(rows, inputs.Length, inputs.Count(i => i.Commits is null),
            discussionMissing, unattributed, unverified.Count)
        {
            YearRows = yearRows,
            WorkItemsCollected = workItems is not null,
            WorkItemSourcesUnavailable = workItems?.Unavailable ?? 0,
            ScopedWorkItems = workItems?.ScopedItems ?? 0,
            WorkItemScope = workItems?.Scope ?? "not collected",
            WorkItemTypes = workItems?.Types ?? [],
            ResolvedStates = workItems?.ResolvedStates ?? [],
            ClosedStates = workItems?.ClosedStates ?? []
        };
        return summary with
        {
            DefaultIndices = rows.Concat(yearRows).GroupBy(row => row.Month)
                .SelectMany(group => ContributionIndex.Calculate(group, summary)).ToArray()
        };
    }

    static Row WithWorkItems(Row row, IEnumerable<WorkItemContributionMetrics.Event> events,
        WorkItemContributionMetrics.Collection? collection)
    {
        if (collection is null || (collection.Unavailable > 0 && collection.ScopedItems == 0)) return row;
        var observed = events.DistinctBy(e => (e.Id, e.Revision)).ToArray();
        int CountItems(Func<WorkItemContributionMetrics.Event, bool> predicate) =>
            observed.Where(predicate).Select(e => e.Id).Distinct().Count();
        return row with
        {
            WorkItemsCreated = CountItems(e => e.Created),
            WorkItemsUpdated = CountItems(e => e.Updated),
            WorkItemComments = observed.Count(e => e.Comment),
            WorkItemsInteracted = CountItems(e => e.Created || e.Updated || e.Comment),
            WorkItemsResolved = observed.Count(e => e.Resolved),
            WorkItemsClosed = observed.Count(e => e.Closed),
            WorkItemsReopened = observed.Count(e => e.Reopened),
            WorkItemRevisions = observed.Length
        };
    }
}
