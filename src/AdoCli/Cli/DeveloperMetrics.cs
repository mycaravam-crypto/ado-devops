namespace AdoCli.Cli;

using System.Globalization;
using System.Net;
using System.Text;
using AdoCli.Api;

/// <summary>Observed contribution events in the existing report's PR scope, not a productivity score.</summary>
public static partial class DeveloperMetrics
{
    public sealed record Input(PullRequest Pr, IReadOnlyList<Commit>? Commits, IReadOnlyList<PrThread>? Threads);
    public sealed record Row(string Developer, string Month, bool Partial, int Opened, int Merged,
        int Abandoned, int Commits, int Comments, int PeerComments, int PeerPrs, double? MedianMergeDays);
    public sealed record Summary(IReadOnlyList<Row> Rows, int ScopedPrs, int CommitSourcesUnavailable,
        int DiscussionSourcesUnavailable, int UnattributedEvents, int UnverifiedIdentities);
    public sealed record Dashboard(string Format, string Project, string Area, DateTimeOffset GeneratedAt,
        int Months, int UnlinkedPullRequests, IReadOnlyList<Period> Timeline, Summary Developers);
    public sealed record Period(string Month, bool Partial);

    public static Dashboard CreateDashboard(DevelopmentMetrics.Report report, IEnumerable<Input> source) =>
        new("ado.developer-metrics/v1", report.Project, report.Area, report.GeneratedAt, report.Months,
            report.UnlinkedPullRequests, report.Timeline.Select(m => new Period(m.Period, m.Partial)).ToArray(),
            Aggregate(report, source));

    sealed class Bucket
    {
        public int Opened, Merged, Abandoned, Commits, Comments, PeerComments;
        public HashSet<(Guid, int)> PeerPrs { get; } = [];
        public List<PullRequest> MergedPrs { get; } = [];
    }

    public static Summary Aggregate(DevelopmentMetrics.Report report, IEnumerable<Input> source)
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
                .Select(c => c.Author)).OfType<IdentityRef>().ToArray();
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
            rows.Add(new(person.Value, month.Period, month.Partial, b.Opened, b.Merged, b.Abandoned,
                b.Commits, b.Comments, b.PeerComments, b.PeerPrs.Count, median));
        }
        return new(rows, inputs.Length, inputs.Count(i => i.Commits is null),
            inputs.Count(i => i.Threads is null), unattributed, unverified.Count);
    }

    public static string Html(Summary summary)
    {
        static string E(string value) => WebUtility.HtmlEncode(value);
        static string V(double? value) => value?.ToString("0.#", CultureInfo.InvariantCulture) ?? "n/a";
        var sb = new StringBuilder("""
            <section id="developer-metrics" aria-labelledby="developer-title">
            <h2 id="developer-title">Developer contribution by month</h2>
            <p class="muted">Observed PR-scoped activity, not a productivity or quality rating. UTC calendar months; partial months are marked. Zero means no observed events, not no work. The observed contributor set is not a team roster.</p>
            <div class="kpis">
            """);
        foreach (var (label, value) in new[] {
            ("Observed contributors", summary.Rows.Select(r => r.Developer).Distinct().Count()),
            ("PRs in scope", summary.ScopedPrs), ("PR commit sources unavailable", summary.CommitSourcesUnavailable),
            ("PR discussion sources unavailable", summary.DiscussionSourcesUnavailable),
            ("Unattributed or undated records", summary.UnattributedEvents), ("Unverified identities", summary.UnverifiedIdentities) })
            sb.Append("<div class=\"kpi\"><strong>").Append(value).Append("</strong><span>").Append(E(label)).Append("</span></div>");
        sb.Append("""
            </div><p class="muted">Commit and comment counts are lower bounds if any source is unavailable. Git commits are counted once per repository/SHA by author date. Only commits and text comments on PRs included in the existing report are observed; direct pushes, deleted comments and system events are excluded. Peer comments are discussion activity, not formal review votes. Git identities are joined only on an unambiguous ADO unique name/email match. Unverified names may be ambiguous. Bots using normal text comments may remain. Median merge duration uses completed PRs with valid dates.</p>
            <div class="dev-controls"><label>Month <select id="dev-month"><option value="">All months</option>
            """);
        foreach (var month in summary.Rows.Select(r => (r.Month, r.Partial)).Distinct().OrderByDescending(m => m.Month))
            sb.Append("<option value=\"").Append(E(month.Month)).Append("\">").Append(E(month.Month))
                .Append(month.Partial ? " (partial)" : "").Append("</option>");
        sb.Append("</select></label><label>Contributor <select id=\"dev-person\"><option value=\"\">All contributors</option>");
        foreach (var person in summary.Rows.Select(r => r.Developer).Distinct().Order(StringComparer.OrdinalIgnoreCase))
            sb.Append("<option value=\"").Append(E(person)).Append("\">").Append(E(person)).Append("</option>");
        sb.Append("""
            </select></label><label>Compare / sort by <select id="dev-metric">
            <option value="2">PRs opened</option><option value="3">PRs merged</option>
            <option value="4">PRs abandoned</option><option value="5">Commits</option>
            <option value="6">Comments</option><option value="7">Peer comments</option>
            <option value="8">Peer PRs discussed</option><option value="9">Median merge days</option>
            </select></label><label>Order <select id="dev-order"><option value="desc">Highest first</option>
            <option value="asc">Lowest first</option></select></label></div>
            <p id="dev-status" class="muted" aria-live="polite"></p>
            <div class="scroll"><table id="dev-table"><thead><tr><th>Contributor</th><th>Month</th>
            <th>PRs opened</th><th>PRs merged</th><th>PRs abandoned</th><th>Commits</th>
            <th>Comments</th><th>Peer comments</th><th>Peer PRs discussed</th><th>Median merge days</th>
            <th>Selected metric</th></tr></thead><tbody>
            """);
        foreach (var r in summary.Rows)
        {
            sb.Append("<tr data-month=\"").Append(E(r.Month)).Append("\" data-person=\"").Append(E(r.Developer))
                .Append("\"><td>").Append(E(r.Developer)).Append("</td><td>").Append(E(r.Month))
                .Append(r.Partial ? " (partial)" : "").Append("</td>");
            foreach (var value in new[] { r.Opened, r.Merged, r.Abandoned, r.Commits, r.Comments, r.PeerComments, r.PeerPrs })
                sb.Append("<td>").Append(value).Append("</td>");
            sb.Append("<td>").Append(V(r.MedianMergeDays)).Append("</td><td class=\"dev-volume\"></td></tr>");
        }
        sb.Append("""
            </tbody></table></div>
            <p class="muted">Comparison bars use the maximum visible value of the chosen metric, not a target or score. Select one completed month for like-for-like calendar comparison; account for allocation, leave, task complexity and non-PR work separately.</p>
            <style>
            .dev-controls{display:flex;flex-wrap:wrap;gap:12px;margin:16px 0}
            .dev-controls label{display:flex;flex-direction:column;gap:4px;font-size:13px;color:var(--muted)}
            .dev-controls select{max-width:100%;padding:8px;border:1px solid var(--line);border-radius:8px;background:var(--surface);color:var(--ink);font:inherit}
            #dev-table td:nth-child(n+3){text-align:right;font-variant-numeric:tabular-nums}
            #dev-table th{white-space:nowrap}#dev-table tr[hidden]{display:none}
            .dev-volume{min-width:110px}.dev-volume .bar{background:var(--accent)}
            </style>
            <script>
            (() => {
                const section = document.getElementById('developer-metrics');
                const month = section.querySelector('#dev-month'), person = section.querySelector('#dev-person');
                const metric = section.querySelector('#dev-metric'), order = section.querySelector('#dev-order');
                const body = section.querySelector('tbody'), rows = Array.from(body.rows);
                const val = row => { const text = row.cells[Number(metric.value)].textContent;
                    return text === 'n/a' ? null : Number(text); };
                function render() {
                    const visible = rows.filter(r => (!month.value || r.dataset.month === month.value) &&
                        (!person.value || r.dataset.person === person.value));
                    const shown = new Set(visible);
                    rows.forEach(r => { r.hidden = !shown.has(r); });
                    visible.sort((a,b) => {
                        const x = val(a), y = val(b);
                        if (x === null || y === null) return x === y ? 0 : x === null ? 1 : -1;
                        return (order.value === 'asc' ? x-y : y-x) ||
                            a.dataset.person.localeCompare(b.dataset.person) || a.dataset.month.localeCompare(b.dataset.month);
                    });
                    const max = visible.reduce((m,r) => Math.max(m,val(r) ?? 0), 0);
                    visible.forEach(r => {
                        const v = val(r), cell = r.cells[10];
                        cell.replaceChildren();
                        if (v !== null) {
                            const bar = document.createElement('div');
                            bar.className = 'bar'; bar.style.width = (max ? v/max*100 : 0) + '%';
                            bar.setAttribute('aria-hidden','true'); cell.append(bar);
                        }
                        body.append(r);
                    });
                    section.querySelector('#dev-status').textContent = visible.length + ' developer-month rows · ' +
                        metric.options[metric.selectedIndex].text + (visible.length ? '' : ' · no observed contributors');
                }
                [month,person,metric,order].forEach(c => c.addEventListener('change',render));
                render();
            })();
            </script></section>
            """);
        return sb.ToString();
    }
}
