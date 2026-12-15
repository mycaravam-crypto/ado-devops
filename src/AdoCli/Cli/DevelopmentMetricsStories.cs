namespace AdoCli.Cli;

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AdoCli.Api;

public static partial class DevelopmentMetrics
{
    public sealed record LinkedTest(int Id, string? Url);
    public sealed record StoryReadiness(int Id, string Title, string State, string? Url,
        bool HasCriteria, string AcceptanceCriteria, string Category,
        IReadOnlyList<LinkedTest> LinkedTests, IReadOnlyList<string> VerificationObjectives);

    // Collection-scoped work item links also work for test cases in another project.
    public static string? WorkItemWebUrl(string server, int id)
    {
        if (id <= 0 || !Uri.TryCreate(server, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return null;
        return uri.AbsoluteUri.TrimEnd('/') + "/_workitems/edit/" + id.ToString(CultureInfo.InvariantCulture);
    }

    private static readonly Regex CriteriaBreaks = new(
        @"<(?:br\b[^>]*|/(?:p|div|li|tr|h[1-6]|blockquote|pre|dt|dd)\s*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Keep table cells (e.g. Given/When/Then tables) apart instead of running their text together.
    private static readonly Regex CriteriaCells = new(@"</t[dh]\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static StoryReadiness DescribeStory(WorkItem story, IEnumerable<int> linkedIds, string server)
    {
        var hasCriteria = HasAcceptanceCriteria(story);
        var html = HiddenMarkup.Replace(story.Field("Microsoft.VSTS.Common.AcceptanceCriteria"), "");
        var text = WebUtility.HtmlDecode(Tags.Replace(CriteriaCells.Replace(CriteriaBreaks.Replace(html, "\n"), "\t"), ""));
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()).Where(line => line.Any(c => !char.IsWhiteSpace(c) &&
                char.GetUnicodeCategory(c) != UnicodeCategory.Format)).ToArray();
        var tests = linkedIds.Distinct().Order().Select(id => new LinkedTest(id, WorkItemWebUrl(server, id))).ToArray();
        var category = (hasCriteria, tests.Length > 0) switch
        {
            (true, true) => "review-coverage",
            (true, false) => "design-candidate",
            (false, true) => "missing-criteria",
            _ => "missing-both"
        };
        // These are source excerpts for human verification, not generated test cases.
        // Do not infer expected behaviour, split sentences or claim semantic testability.
        var objectives = hasCriteria && tests.Length == 0 ? lines.Distinct().ToArray() : [];
        return new(story.Id, story.Field("System.Title"), story.Field("System.State"),
            WorkItemWebUrl(server, story.Id), hasCriteria, string.Join("\n", lines), category, tests, objectives);
    }

    private static string StoryLink(string? url, string label)
    {
        var encoded = WebUtility.HtmlEncode(label);
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" && uri.UserInfo.Length == 0
            ? $"<a href=\"{WebUtility.HtmlEncode(uri.AbsoluteUri)}\" target=\"_blank\" rel=\"noopener noreferrer\">{encoded}</a>"
            : encoded;
    }

    public static string StoryInventoryHtml(IReadOnlyList<StoryReadiness> stories)
    {
        static string E(string value) => WebUtility.HtmlEncode(value);
        if (stories.Count == 0) return "";
        var candidates = stories.Count(s => s.Category == "design-candidate");
        var withoutTests = stories.Count(s => s.LinkedTests.Count == 0);
        var sb = new StringBuilder("<section id=\"story-inventory\"><h2>Test design candidates</h2>");
        sb.Append("<p><strong>").Append(candidates).Append(" / ").Append(withoutTests)
            .Append("</strong> stories without linked tests have acceptance criteria (")
            .Append(Percent(candidates, withoutTests)).Append("). These are candidates, not verified testable requirements.</p>");
        sb.Append("<p class=\"muted\">")
            .Append(stories.Count(s => s.Category == "review-coverage")).Append(" with criteria and tests · ")
            .Append(candidates).Append(" design candidates · ")
            .Append(stories.Count(s => s.Category == "missing-criteria")).Append(" with tests but no criteria · ")
            .Append(stories.Count(s => s.Category == "missing-both")).Append(" missing both.</p>");
        sb.Append("""
            <div class="story-tools">
              <label for="story-search">Search stories</label><input id="story-search" type="search" placeholder="ID, title, state or criteria">
              <label for="story-category">Readiness</label><select id="story-category">
                <option value="design-candidate" selected>Design candidates</option>
                <option value="all">All stories</option>
                <option value="review-coverage">Review coverage</option>
                <option value="missing-criteria">Tests but no criteria</option>
                <option value="missing-both">Missing both</option>
              </select>
              <label for="story-state">State</label><select id="story-state"><option value="">All states</option>
            """);
        foreach (var state in stories.Select(s => s.State).Where(s => s.Length > 0).Distinct().Order())
            sb.Append("<option value=\"").Append(E(state)).Append("\">").Append(E(state)).Append("</option>");
        sb.Append("""
            </select><span id="story-count" aria-live="polite"></span></div>
            <div class="scroll"><table id="story-table"><thead><tr>
            <th aria-sort="ascending"><button type="button" data-sort="id">ID</button></th>
            <th><button type="button" data-sort="title">User story</button></th>
            <th><button type="button" data-sort="state">State</button></th>
            <th><button type="button" data-sort="tests">Linked tests</button></th>
            <th>Action / acceptance criteria</th></tr></thead><tbody>
            """);
        foreach (var story in stories.OrderBy(s => s.Id))
        {
            var action = story.Category switch
            {
                "design-candidate" => "Design tests",
                "review-coverage" => "Review coverage",
                "missing-criteria" => "Improve traceability",
                _ => "Clarify requirements"
            };
            sb.Append("<tr data-category=\"").Append(E(story.Category))
                .Append("\" data-state=\"").Append(E(story.State)).Append("\" data-id=\"").Append(story.Id)
                .Append("\" data-tests=\"").Append(story.LinkedTests.Count).Append("\"><td>")
                .Append(StoryLink(story.Url, $"#{story.Id}")).Append("</td><td>")
                .Append(StoryLink(story.Url, story.Title)).Append("</td><td>").Append(E(story.State))
                .Append("</td><td>").Append(story.LinkedTests.Count);
            if (story.LinkedTests.Count > 0)
            {
                sb.Append("<details><summary>Test case IDs</summary>");
                foreach (var test in story.LinkedTests)
                    sb.Append(StoryLink(test.Url, $"#{test.Id}")).Append(' ');
                sb.Append("</details>");
            }
            sb.Append("</td><td><strong>").Append(action).Append("</strong><details><summary>Acceptance criteria</summary><p class=\"criteria-text\">")
                .Append(E(story.AcceptanceCriteria.Length > 0 ? story.AcceptanceCriteria :
                    story.HasCriteria ? "Non-text criteria present; open the story to inspect them." : "No acceptance criteria found."))
                .Append("</p>");
            if (story.Category == "design-candidate")
            {
                sb.Append("<p><strong>Candidate verification objectives</strong></p><p class=\"muted\">Review each source excerpt for measurable expected results and derive test steps. These are not generated or validated test cases.</p>");
                if (story.VerificationObjectives.Count == 0)
                    sb.Append("<p>Inspect the original story for non-text acceptance criteria.</p>");
                else
                {
                    sb.Append("<ul>");
                    foreach (var objective in story.VerificationObjectives)
                        sb.Append("<li>").Append(E(objective)).Append("</li>");
                    sb.Append("</ul>");
                }
            }
            sb.Append("</details></td></tr>");
        }
        sb.Append("""
            </tbody></table></div><p id="story-empty" class="muted" hidden>No stories match these filters. Choose "All stories" or clear the search to see more.</p></section>
            <style>
            .story-tools{display:flex;flex-wrap:wrap;gap:8px;align-items:center;margin:12px 0}
            .story-tools input,.story-tools select,#story-table button{font:inherit;color:var(--text);background:var(--surface);border:1px solid var(--line);border-radius:5px;padding:5px}
            #story-table a{color:var(--accent)}#story-table tr[hidden]{display:none}
            #story-table td{vertical-align:top}.criteria-text{white-space:pre-wrap;overflow-wrap:anywhere}
            </style>
            <script>
            (() => {
              const table = document.getElementById('story-table');
              const rows = [...table.tBodies[0].rows];
              const search = document.getElementById('story-search');
              const category = document.getElementById('story-category');
              const state = document.getElementById('story-state');
              const count = document.getElementById('story-count');
              let sortKey = 'id', descending = false;
              function update() {
                const q = search.value.trim().toLowerCase();
                let visible = 0;
                for (const row of rows) {
                  row.hidden = !(category.value === 'all' || row.dataset.category === category.value)
                    || (state.value !== '' && row.dataset.state !== state.value)
                    || !row.textContent.toLowerCase().includes(q);
                  if (!row.hidden) visible++;
                }
                rows.sort((a,b) => {
                  const compare = sortKey === 'id' || sortKey === 'tests'
                    ? Number(a.dataset[sortKey])-Number(b.dataset[sortKey])
                    : a.cells[sortKey === 'title' ? 1 : 2].textContent.localeCompare(b.cells[sortKey === 'title' ? 1 : 2].textContent);
                  return descending ? -compare : compare;
                });
                rows.forEach(row => table.tBodies[0].appendChild(row));
                count.textContent = visible + ' / ' + rows.length + ' stories';
                document.getElementById('story-empty').hidden = visible !== 0;
              }
              table.querySelectorAll('button[data-sort]').forEach(button => button.addEventListener('click', () => {
                const key = button.dataset.sort;
                descending = sortKey === key ? !descending : false;
                sortKey = key; update();
                table.querySelectorAll('th').forEach(th => th.removeAttribute('aria-sort'));
                button.closest('th').setAttribute('aria-sort', descending ? 'descending' : 'ascending');
              }));
              search.addEventListener('input', update);
              category.addEventListener('change', update);
              state.addEventListener('change', update);
              update();
            })();
            </script>
            """);
        return sb.ToString();
    }
}
