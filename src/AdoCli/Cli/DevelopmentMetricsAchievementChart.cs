namespace AdoCli.Cli;

using System.Globalization;
using System.Net;
using System.Text;

public static partial class DevelopmentMetrics
{
    /// <summary>Offline annual comparison with a common zero baseline and exact labels.</summary>
    private static string YearlyAchievementChart(AnnualAchievements data)
    {
        var total = data.Years.Sum(year => year.WorkItemsCreated);
        var max = Math.Max(1, data.Years.Select(year => year.WorkItemsCreated).DefaultIfEmpty().Max());
        var sb = new StringBuilder("""
            <section id="achievement-chart" aria-label="Annual creation comparison">
              <div class="achievement-controls">
                <label for="achievement-year">Year</label>
                <select id="achievement-year"><option value="">All years</option>
            """);
        foreach (var year in data.Years.Reverse())
            sb.Append("<option value=\"").Append(year.Year).Append("\">").Append(year.Year)
                .Append(year.Partial ? " (YTD)" : "").Append("</option>");
        sb.Append("</select><label for=\"achievement-type\">Work item type</label><select id=\"achievement-type\"><option value=\"0\">All types</option>");
        for (var i = 0; i < data.WorkItemTypes.Count; i++)
            sb.Append("<option value=\"").Append(i + 1).Append("\">").Append(WebUtility.HtmlEncode(data.WorkItemTypes[i])).Append("</option>");
        sb.Append("</select></div><div class=\"achievement-heading\"><div><span class=\"muted\">Created work items</span><strong id=\"achievement-total\" aria-live=\"polite\">")
            .Append(total).Append("</strong></div><p id=\"achievement-description\" class=\"muted\">All types · All years</p></div>")
            .Append("<div class=\"achievement-bars\" role=\"group\" aria-label=\"Annual counts, zero baseline\">");
        foreach (var year in data.Years)
        {
            var width = (100d * year.WorkItemsCreated / max).ToString("0.##", CultureInfo.InvariantCulture);
            sb.Append("<div class=\"achievement-row\" data-year=\"").Append(year.Year).Append("\">")
                .Append("<span class=\"achievement-year-label\">").Append(year.Year).Append(year.Partial ? " <small>YTD</small>" : "").Append("</span>")
                .Append("<div class=\"achievement-track\" aria-hidden=\"true\"><div class=\"achievement-bar")
                .Append(year.Partial ? " achievement-partial" : "").Append("\" style=\"width:").Append(width).Append("%\"></div></div>")
                .Append("<strong class=\"achievement-value\">").Append(year.WorkItemsCreated).Append("</strong></div>");
        }
        sb.Append("""
            </div><div class="achievement-axis muted"><span>0</span><span id="achievement-max">
            """).Append(max).Append("""
            </span></div>
            <p class="muted achievement-note">Bar length uses the maximum for the selected type across all available years. Dashed outline = partial current year. Exact counts remain in the table below.</p>
            </section>
            <style>
            #achievement-chart{border:1px solid var(--line);border-radius:8px;padding:20px;margin:16px 0}
            .achievement-controls{display:flex;flex-wrap:wrap;align-items:center;gap:8px 12px}
            .achievement-controls select{font:inherit;color:var(--ink);background:var(--surface);border:1px solid var(--line);border-radius:4px;padding:6px;max-width:100%}
            .achievement-heading{display:flex;align-items:end;justify-content:space-between;flex-wrap:wrap;gap:12px;margin:20px 0}
            .achievement-heading strong{display:block;color:var(--ink);font-size:30px;font-variant-numeric:tabular-nums;line-height:1.15}
            .achievement-heading p{margin:0}.achievement-bars{display:grid;gap:10px;max-height:352px;overflow:auto}
            .achievement-row{display:grid;grid-template-columns:88px minmax(0,1fr) 64px;gap:12px;align-items:center}
            .achievement-row[hidden],#achievement-table tr[hidden]{display:none}
            .achievement-year-label{font-size:13px;font-variant-numeric:tabular-nums;color:var(--ink)}
            .achievement-year-label small{font-size:10px;color:var(--muted)}
            .achievement-track{height:20px;border-left:1px solid var(--muted);background:var(--canvas)}
            .achievement-bar{height:100%;background:var(--accent);border-radius:0 3px 3px 0}
            .achievement-partial{background:transparent;border:2px dashed var(--accent)}
            .achievement-value{text-align:right;font-size:14px;font-variant-numeric:tabular-nums;color:var(--ink)}
            .achievement-axis{display:flex;justify-content:space-between;margin:6px 76px 0 100px;font-size:11px}
            .achievement-note{font-size:12px;margin:12px 0 0}.achievement-diagnostics{margin:12px 0}.achievement-diagnostics summary{cursor:pointer;color:var(--accent)}
            #achievement-table th:not(:first-child),#achievement-table td{text-align:right;font-variant-numeric:tabular-nums}
            @media print{.achievement-controls{display:none}.achievement-bars{max-height:none;overflow:visible}.achievement-bar{-webkit-print-color-adjust:exact;print-color-adjust:exact}}
            @media(max-width:480px){#achievement-chart{padding:12px}.achievement-row{grid-template-columns:74px minmax(0,1fr) 48px;gap:8px}.achievement-axis{margin-left:82px;margin-right:56px}}
            </style>
            """);
        return sb.ToString();
    }

    private const string YearlyAchievementChartScript = """
        <script>
        (() => {
          const year = document.getElementById('achievement-year');
          const type = document.getElementById('achievement-type');
          const rows = [...document.querySelectorAll('#achievement-table tbody tr')];
          const bars = [...document.querySelectorAll('#achievement-chart .achievement-row')];
          function update() {
            const column = Number(type.value) + 1;
            const values = rows.map(row => Number(row.cells[column].textContent) || 0);
            const max = Math.max(1, ...values);
            let sum = 0;
            rows.forEach((row, i) => {
              const visible = !year.value || row.dataset.year === year.value;
              row.hidden = !visible;
              bars[i].hidden = !visible;
              bars[i].querySelector('.achievement-bar').style.width = (100 * values[i] / max) + '%';
              bars[i].querySelector('.achievement-value').textContent = values[i].toLocaleString('en-US');
              if (visible) sum += values[i];
            });
            document.getElementById('achievement-max').textContent = max.toLocaleString('en-US');
            document.getElementById('achievement-total').textContent = sum.toLocaleString('en-US');
            document.getElementById('achievement-description').textContent =
              type.selectedOptions[0].textContent + ' · ' + year.selectedOptions[0].textContent;
          }
          year.addEventListener('change', update);
          type.addEventListener('change', update);
          update();
        })();
        </script>
        """;
}
