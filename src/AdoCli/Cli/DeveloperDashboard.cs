namespace AdoCli.Cli;

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using AdoCli.Api;

public static partial class DeveloperMetrics
{
    /// <summary>Standalone, offline developer report; no external JavaScript, fonts or network requests.</summary>
    public static string DashboardHtml(Dashboard report)
    {
        static string E(string? value) => WebUtility.HtmlEncode(value ?? "");
        static string V(double? value) => value?.ToString("0.#", CultureInfo.InvariantCulture) ?? "n/a";
        var sb = new StringBuilder("""
            <!doctype html><html lang="en"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <meta name="color-scheme" content="light dark">
            <title>Developer contribution dashboard</title>
            <style>
            :root{color-scheme:light dark;--canvas:#f3f5f8;--surface:#fff;--ink:#172334;--text:#344457;--muted:#5c6b7e;--line:#dce2eb;--accent:#235bbd;--accent2:#168567;--soft:#eef3fb}
            @media(prefers-color-scheme:dark){:root{--canvas:#101620;--surface:#192331;--ink:#f1f5fb;--text:#d2ddeb;--muted:#a3b3c6;--line:#35465a;--accent:#8eb7ff;--accent2:#59b99d;--soft:#26374f}}
            *{box-sizing:border-box}body{margin:0;padding:24px 16px;background:var(--canvas);color:var(--text);font:15px/1.5 system-ui,Segoe UI,sans-serif}
            main{max-width:1440px;margin:auto}h1,h2,h3{color:var(--ink);line-height:1.25;margin:0}h1{font-size:clamp(24px,3vw,34px)}h2{font-size:20px}h3{font-size:15px}p{margin:8px 0}.muted{color:var(--muted);font-size:13px}.eyebrow{font-size:12px;letter-spacing:.08em;text-transform:uppercase;color:var(--muted)}
            .panel{background:var(--surface);border:1px solid var(--line);border-radius:12px;padding:24px;min-width:0}.layout{display:grid;grid-template-columns: minmax(220px,270px) minmax(0,1fr);gap:16px;align-items:start}.stack{display:grid;gap:16px;min-width:0}.header{margin-bottom:24px}.controls{display:grid;gap:16px}.control{display:grid;gap:4px}label,legend{font-size:13px;font-weight:600;color:var(--ink)}
            button,select,input[type=search],input[type=number]{font:inherit;color:var(--ink);background:var(--surface);border:1px solid var(--line);border-radius:6px;padding:8px;max-width:100%;min-width:0}button{cursor:pointer}button[aria-pressed=true]{background:var(--soft);border-color:var(--accent);font-weight:600}button:focus-visible,select:focus-visible,input:focus-visible,summary:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
            .actions{display:flex;flex-wrap:wrap;gap:8px}.people{max-height:300px;overflow:auto;display:grid;gap:4px;padding:4px 2px}.person{display:flex;align-items:flex-start;gap:8px;padding:4px;overflow-wrap:anywhere;font-weight:400}.person input{accent-color:var(--accent);flex:none}.dot{display:inline-block;width:10px;height:10px;border-radius:50%;flex:none;margin-top:5px}
            fieldset{margin:0;padding:0;border:0;min-width:0}#dev-weights{display:grid;gap:8px}.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(130px,1fr));gap:12px}.card{border:1px solid var(--line);border-radius:8px;padding:16px}.card strong{display:block;color:var(--ink);font-size:26px;font-variant-numeric:tabular-nums}.card span{font-size:12px;color:var(--muted)}.heading{display:flex;justify-content:space-between;align-items:flex-start;flex-wrap:wrap;gap:8px;margin-bottom:16px}
            .bars{display:grid;gap:12px}.bar-row{display:grid;grid-template-columns:minmax(110px,210px) minmax(0,1fr) 64px;gap:8px;align-items:center;font-size:13px}.bar-name{overflow-wrap:anywhere}.bar-track{position:relative;background:var(--soft);height:18px;border-radius:4px;overflow:hidden}.bar-fill{height:100%;border-radius:3px;background:var(--accent)}.median-mark{position:absolute;top:0;bottom:0;border-left:2px dashed var(--ink)}.num{text-align:right;font-variant-numeric:tabular-nums}
            .donut-layout{display:grid;grid-template-columns:minmax(180px,300px) minmax(0,1fr);align-items:center;gap:24px}.donut-layout svg{width:100%;max-height:300px}.legend{display:grid;gap:8px}.legend-row{display:grid;grid-template-columns:12px minmax(0,1fr) auto;gap:8px;font-size:13px;overflow-wrap:anywhere}.scroll{overflow:auto}svg{display:block;max-width:100%;color:var(--ink)}.trend-svg{width:100%;height:auto;min-width:540px;max-width:none}.trend-key{display:flex;flex-wrap:wrap;gap:8px 16px;margin-top:12px}.trend-key span{display:inline-flex;align-items:center;gap:6px;font-size:12px;overflow-wrap:anywhere}
            table{width:100%;border-collapse:collapse;font-size:13px}th,td{border-bottom:1px solid var(--line);padding:10px 8px;text-align:left;white-space:nowrap}th{font-size:12px;color:var(--muted);font-weight:600}td:first-child{white-space:normal;min-width:130px;overflow-wrap:anywhere}#dev-table td:nth-child(n+2){text-align:right;font-variant-numeric:tabular-nums}tr[hidden],[hidden]{display:none!important}.heat-cell{text-align:center;font-variant-numeric:tabular-nums}.heat-cell span{display:block;border-radius:4px;padding:6px;min-width:38px;border:1px solid var(--line)}.empty{padding:24px;text-align:center;color:var(--muted);border:1px dashed var(--line);border-radius:8px}summary{cursor:pointer;color:var(--accent);font-weight:600}.warning{border-left:3px solid var(--accent);padding-left:12px}.footer{margin-top:16px}
            @media(max-width:850px){.layout{grid-template-columns:1fr}.people{max-height:180px}.panel{padding:16px}.donut-layout{grid-template-columns:1fr}.bar-row{grid-template-columns:minmax(80px,130px) minmax(0,1fr) 50px}}@media print{body{padding:0;background:#fff}.layout{display:block}.controls{display:none}.panel{break-inside:avoid;margin-bottom:12px}.bar-fill,.heat-cell span{-webkit-print-color-adjust:exact;print-color-adjust:exact}}
            </style></head><body><main>
            <header class="header"><p class="eyebrow">Azure DevOps · Development performance</p>
            <h1>Developer contribution by month</h1>
            """);
        sb.Append("<p>").Append(E(report.Project)).Append(" · ").Append(E(report.Area)).Append("</p><p class=\"muted\">Generated (UTC): ")
            .Append(report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
            .Append(" · ").Append(report.Months).Append(" calendar months · Named contribution data — restricted access</p></header>");
        sb.Append("""
            <div class="layout"><aside class="panel controls" aria-label="Dashboard filters">
            <h2>Compare contributors</h2>
            <label class="control">Focus KPI<select id="dev-metric">
            <option value="oci" selected>Overall Contribution Index</option><option value="opened">PRs opened</option><option value="merged">PRs merged</option>
            <option value="abandoned">PRs abandoned</option><option value="commits">Commits</option>
            <option value="comments">Comments</option><option value="peerComments">Peer comments</option>
            <option value="peerPrs">Peer PRs discussed</option><option value="medianMergeDays">Median merge days</option>
            <option value="workItemsCreated">Work items created</option><option value="workItemsUpdated">Work items updated</option>
            <option value="workItemComments">Work item history discussions</option><option value="workItemsInteracted">Work items interacted with</option>
            <option value="workItemsResolved">Resolved transitions</option><option value="workItemsClosed">Closed transitions</option>
            <option value="workItemsReopened">Reopened transitions</option><option value="workItemRevisions">Work item revisions</option></select></label>
            <fieldset id="dev-weights"><legend>Index weights (relative)</legend>
            <label class="control">Delivery <input id="weight-merged" type="number" min="0" max="100" step="1" value="1"></label>
            <label class="control">Collaboration <input id="weight-peerPrs" type="number" min="0" max="100" step="1" value="1"></label>
            <label class="control">Work items <input id="weight-workItemsInteracted" type="number" min="0" max="100" step="1" value="1"></label>
            <button type="button" id="dev-reset-weights">Reset weights</button><p class="muted" id="dev-effective-weights"></p></fieldset>
            <label class="control">Comparison period (UTC)<select id="dev-month"><optgroup label="Calendar years">
            """);
        var years = Years(report.Timeline);
        foreach (var year in years.Reverse())
            sb.Append("<option value=\"").Append(E(year.Year)).Append("\">").Append(E(year.Year))
                .Append(" (").Append(E(year.Describe())).Append(')')
                .Append("</option>");
        sb.Append("</optgroup><optgroup label=\"Calendar months\">");
        var defaultMonth = report.Timeline.LastOrDefault(m => !m.Partial)?.Month ?? report.Timeline.LastOrDefault()?.Month;
        foreach (var month in report.Timeline.Reverse())
            sb.Append("<option value=\"").Append(E(month.Month)).Append('"').Append(month.Month == defaultMonth ? " selected" : "")
                .Append('>').Append(E(month.Month)).Append(month.Partial ? " (partial)" : "").Append("</option>");
        sb.Append("""
            </optgroup></select></label>
            <fieldset><legend>Developers</legend><div class="actions">
            <button type="button" id="dev-all">Select all</button><button type="button" id="dev-none">Clear</button></div>
            <label class="control">Find developer<input id="dev-search" type="search" placeholder="Filter names"></label>
            <div class="people" id="dev-people">
            """);
        var people = report.Developers.Rows.Select(r => r.Developer).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToArray();
        for (var i = 0; i < people.Length; i++)
            sb.Append("<label class=\"person\"><input type=\"checkbox\" value=\"").Append(i).Append("\" checked><span class=\"dot\" aria-hidden=\"true\"></span><span>")
                .Append(E(people[i])).Append("</span></label>");
        sb.Append("""
            </div></fieldset><p id="dev-selection" class="muted" aria-live="polite"></p>
            <p class="muted">Selection applies to every chart and table. Search only hides names in this selector; it does not change selection.</p>
            </aside><div class="stack" id="developer-metrics">
            <section class="panel" aria-labelledby="dev-overview-title"><div class="heading"><div>
            <h2 id="dev-overview-title">Selected period</h2><p id="dev-context" class="muted" aria-live="polite"></p></div></div>
            <div class="cards" id="dev-cards"></div><p id="dev-coverage-note" class="muted warning"></p></section>
            <section class="panel" aria-labelledby="dev-compare-title"><div class="heading"><div>
            <h2 id="dev-compare-title">Developer comparison</h2><p id="dev-compare-subtitle" class="muted"></p></div>
            <div class="actions" role="group" aria-label="Comparison chart type"><button id="dev-bar" type="button" aria-pressed="true">Bar</button>
            <button id="dev-donut" type="button" aria-pressed="false">Donut</button></div></div>
            <div id="dev-comparison"></div><div class="trend-key" id="dev-index-legend"></div><p class="muted" id="dev-compare-note"></p>
            <details><summary>Calculation and weighting methodology</summary>
            <p>For each dimension: normalized points = 100 × observed value / selected contributor mean. Index = sum of normalized points × effective weight. The selected median is the median of individual indices, not a normalization denominator or a target. A zero mean, unavailable source or zero weight excludes that dimension for everyone; remaining weights are normalized to sum to one. All excluded means no index.</p>
            <p>Each month and year uses its own selected group reference. Changes in index over time reflect relative contribution, not absolute growth. Index points are not percentages of productivity. A score of 100 equals the cohort mean. The index is not suitable for individual performance decisions.</p></details></section>
            <section class="panel"><div class="heading"><div><h2>Monthly KPI development</h2>
            <p class="muted">Monthly breakdown · selected year or full reporting window in month mode · missing durations are gaps · * partial month</p></div></div>
            <div class="scroll" id="dev-trend"></div><div class="trend-key" id="dev-trend-key"></div></section>
            <section class="panel"><h2>Monthly activity heatmap</h2>
            <p class="muted">Darker cells indicate higher observed values, not better performance. Exact values are shown; * partial month.</p>
            <div class="scroll" id="dev-heat"></div></section>
            <section class="panel"><div class="heading"><div><h2>Detailed comparison</h2>
            <p class="muted">Selected period and developers · raw counts, median reference and transparent index breakdown</p></div>
            <label class="control">Sort by<select id="dev-sort"><option value="focus">Focus KPI</option></select></label><label class="control">Order<select id="dev-order"><option value="desc">Highest first</option><option value="asc">Lowest first</option></select></label></div>
            <div class="scroll"><table id="dev-table"><thead><tr><th rowspan="2" scope="col">Contributor</th><th colspan="4" scope="colgroup">Delivery</th><th colspan="3" scope="colgroup">PR collaboration</th><th scope="colgroup">Flow</th><th colspan="8" scope="colgroup">Work items</th><th colspan="2" scope="colgroup">Comparison</th>
            </tr><tr id="dev-column-heads"></tr></thead><tbody></tbody></table></div><p id="dev-status" class="muted" aria-live="polite"></p>
            <p class="muted" id="dev-focus-explanation"></p><div id="dev-breakdowns"></div></section>
            <section class="panel"><h2>Data coverage and definitions</h2><div class="cards">
            """);
        foreach (var (label, value) in new[] {
            ("Scoped PRs", report.Developers.ScopedPrs), ("Unlinked PR candidates", report.UnlinkedPullRequests),
            ("Missing commit sources", report.Developers.CommitSourcesUnavailable), ("Missing discussion sources", report.Developers.DiscussionSourcesUnavailable), ("Scoped work items", report.Developers.ScopedWorkItems), ("Missing work item sources", report.Developers.WorkItemSourcesUnavailable),
            ("Unattributed or undated records", report.Developers.UnattributedEvents), ("Unverified identities", report.Developers.UnverifiedIdentities) })
            sb.Append("<div class=\"card\"><strong>").Append(value).Append("</strong><span>").Append(E(label)).Append("</span></div>");
        sb.Append("""
            </div><p class="muted">Observed PR and work item activity, not a productivity or quality rating. Zero means no observed events, not no work. The observed contributor set is not a team roster. Missing sources make counts lower bounds. Direct pushes and activity on PRs outside the existing scope are not captured. Partial months are not comparable to completed months without context.</p>
            <details><summary>KPI definitions and interpretation</summary>
            <p>Opened PRs are attributed to the original author at creation; merged and abandoned PRs at closure. Commits are unique per repository/SHA by Git author date. Comments are nondeleted text comments by publication date; peer comments exclude the PR author and peer PRs count distinct other-author PRs per selected period, deduplicated across months for annual comparisons. Median merge duration uses valid creation-to-completion intervals of merged PRs across the selected period, not an average of monthly medians. Selected median is the median of selected developers' period KPI values, not a team-wide or pooled PR median. Duration has no meaningful contribution share.</p>
            <p>Git identities are joined only on an unambiguous exact ADO unique name/email match. Unverified identities may be ambiguous. Bots posting normal text may remain. No capacity, leave, task complexity or work outside the collected sources is represented. Restrict access to named reports.</p></details></section>
            <section class="panel"><h2>Work item scope</h2><p id="dev-work-scope"></p><p class="muted">Created and updated use distinct item IDs; interacted is their union with history discussions. History discussions are a revision-based proxy, not a complete count of modern comment API events. Resolved, closed and reopened count transitions, not assignments. Revisions include technical changes. Annual distinct items are deduplicated across months.</p></section>
            </div></div><noscript><section class="panel footer"><h2>Developer-month data (JavaScript disabled)</h2><p>Interactive charts require JavaScript. All observed monthly rows are listed below.</p><div class="scroll"><table><thead><tr><th>Developer</th><th>Month</th><th>Opened</th><th>Merged</th><th>Abandoned</th><th>Commits</th><th>Comments</th><th>Peer comments</th><th>Peer PRs</th><th>Median merge days</th></tr></thead><tbody>
            """);
        foreach (var row in report.Developers.Rows)
            sb.Append("<tr><td>").Append(E(row.Developer)).Append("</td><td>").Append(E(row.Month)).Append(row.Partial ? " *" : "")
                .Append("</td><td>").Append(row.Opened).Append("</td><td>").Append(row.Merged).Append("</td><td>").Append(row.Abandoned)
                .Append("</td><td>").Append(row.Commits).Append("</td><td>").Append(row.Comments).Append("</td><td>").Append(row.PeerComments)
                .Append("</td><td>").Append(row.PeerPrs).Append("</td><td>").Append(V(row.MedianMergeDays)).Append("</td></tr>");
        // Default System.Text.Json escaping protects the raw-text script element against closing tags.
        var payload = JsonSerializer.Serialize(new { people, timeline = report.Timeline, years = years.Select(y => new { y.Year, y.Partial, y.FirstMonth, y.LastMonth, Description = y.Describe() }), rows = report.Developers.Rows, yearRows = report.Developers.YearRows,
            commitMissing = report.Developers.CommitSourcesUnavailable, discussionMissing = report.Developers.DiscussionSourcesUnavailable, workCollected = report.Developers.WorkItemsCollected,
            workMissing = report.Developers.WorkItemSourcesUnavailable, workScope = report.Developers.WorkItemScope,
            workTypes = report.Developers.WorkItemTypes, resolvedStates = report.Developers.ResolvedStates, closedStates = report.Developers.ClosedStates,
            indexMethod = report.Developers.IndexMethod },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        sb.Append("</tbody></table></div></section></noscript></main><script type=\"application/json\" id=\"dev-data\">")
            .Append(payload).Append("</script>").Append(DashboardScript).Append("</body></html>");
        return sb.ToString();
    }

    const string DashboardScript = """
        <script>
        (() => {
          'use strict';
          const $ = id => document.getElementById(id);
          const data = JSON.parse($('dev-data').textContent);
          const palette = ['#3270ca','#16856f','#b77915','#8965bd','#a44e69','#397f9f','#787b34','#b35d35'];
          const color = i => palette[i % palette.length];
          const boxes = Array.from($('dev-people').querySelectorAll('input[type=checkbox]'));
          boxes.forEach((b,i) => b.parentElement.querySelector('.dot').style.background = color(i));
          const allMonths = data.timeline;
          const years = data.years;
          let months = allMonths;
          const byPerson = new Map(data.people.map((n,i) => [n,{i,months:new Map()}]));
          [...data.rows,...data.yearRows].forEach(r => byPerson.get(r.developer).months.set(r.month,r));
          const keys = ['opened','merged','abandoned','commits','comments','peerComments','peerPrs','medianMergeDays','workItemsCreated','workItemsUpdated','workItemComments','workItemsInteracted','workItemsResolved','workItemsClosed','workItemsReopened','workItemRevisions','oci'];
          const labels = ['Opened','Merged','Abandoned','Commits','Comments','Peer comments','Peer PRs','Median merge days','Created','Updated','History discussions','Interacted','Resolved','Closed','Reopened','Revisions','Index'];
          const definitions = ['PRs created by original author','PRs completed by original author','PRs abandoned by original author','Distinct repository/SHA by Git author date','Nondeleted text PR comments','Comments on another author’s PR','Distinct other-author PRs discussed','Median elapsed days from creation to completion; higher means longer','Distinct items created','Distinct items substantively updated','Revision history discussion entries (proxy)','Distinct items created, updated or discussed','Transitions into configured resolved states','Transitions into configured closed states','Transitions from closed to neither closed nor resolved','All observed revisions including technical changes','Weighted normalized activity; not a productivity score'];
          const dimensions = data.indexMethod.dimensions;
          const dimColors = ['#3270ca','#16856f','#8965bd'];
          const weight = d => {const v=Number($('weight-'+d.key).value);return Number.isFinite(v)?Math.max(0,Math.min(100,v)):0;};
          const available = k => k==='merged'||(k==='peerPrs'&&data.discussionMissing===0)||(k==='workItemsInteracted'&&data.workCollected&&data.workMissing===0);
          const sort = $('dev-sort');
          keys.forEach((k,i)=>{const o=document.createElement('option');o.value=k;o.textContent=labels[i];sort.append(o);const th=document.createElement('th');th.scope='col';const b=document.createElement('button');b.type='button';b.textContent=labels[i];b.title=definitions[i];b.addEventListener('click',()=>{sort.value=k;render();});th.append(b);$('dev-column-heads').append(th);});
          const deviationHead=document.createElement('th');deviationHead.textContent='Focus vs. median';deviationHead.scope='col';$('dev-column-heads').append(deviationHead);
          $('dev-work-scope').textContent=data.workScope+' · types: '+(data.workTypes.join(', ')||'all')+' · resolved: '+data.resolvedStates.join(', ')+' · closed: '+data.closedStates.join(', ');
          let indexCache = new Map();
          const metric = $('dev-metric'), month = $('dev-month'), order = $('dev-order');
          let chart = 'bar';
          const fmt = v => v == null ? 'n/a' : new Intl.NumberFormat('en',{maximumFractionDigits:1}).format(v);
          const el = (tag, cls, text) => {const e=document.createElement(tag);if(cls)e.className=cls;if(text!=null)e.textContent=text;return e;};
          const svg = (tag, attrs={}, text) => {const e=document.createElementNS('http://www.w3.org/2000/svg',tag);Object.entries(attrs).forEach(([k,v])=>e.setAttribute(k,String(v)));if(text!=null)e.textContent=text;return e;};
          const empty = (host,msg) => host.append(el('div','empty',msg));
          const median = vals => {const a=vals.slice().sort((x,y)=>x-y);return a.length?(a[Math.floor((a.length-1)/2)]+a[Math.floor(a.length/2)])/2:null;};
          const raw = (name,m,k) => byPerson.get(name).months.get(m)?.[k] ?? null;
          function indexFor(names,period) {
            const all=dimensions.map((d,i)=>{const vals=names.map(n=>raw(n,period,d.key));return {...d,i,requested:weight(d),mean:vals.length&&vals.every(v=>v!=null)?vals.reduce((a,b)=>a+b,0)/vals.length:null};});
            const active=all.filter(d=>available(d.key)&&d.mean>0&&d.requested>0);
            const sum=active.reduce((a,d)=>a+d.requested,0);
            all.forEach(d=>d.effective=active.includes(d)?d.requested/sum:0);
            const scores=new Map(names.map(n=>{const parts=all.map(d=>{const value=raw(n,period,d.key),normalized=d.effective?100*value/d.mean:null;return {...d,value,normalized,points:normalized==null?null:normalized*d.effective};});return [n,{parts,score:sum?parts.reduce((a,d)=>a+(d.points??0),0):null}];}));
            return {all,scores};
          }
          const get = (name,m,k) => k==='oci'?(indexCache.get(m)?.scores.get(name)?.score??null):raw(name,m,k);
          const title = () => metric.options[metric.selectedIndex].text;
          function card(label,value) {const c=el('div','card');c.append(el('strong','',value),el('span','',label));return c;}
          function tableCell(row,tag,text,cls) {const c=el(tag,cls,text);row.append(c);return c;}
          function render() {
            const names=boxes.filter(b=>b.checked).map(b=>data.people[Number(b.value)]);
            const key=metric.value, duration=key==='medianMergeDays', composite=key==='oci';
            if(duration||composite)chart='bar';
            $('dev-bar').setAttribute('aria-pressed',String(chart==='bar'));
            $('dev-donut').setAttribute('aria-pressed',String(chart==='donut'));
            $('dev-donut').disabled=duration||composite;
            $('dev-selection').textContent=names.length+' of '+data.people.length+' contributors selected';
            const year=years.find(y=>y.year===month.value);
            months=year?allMonths.filter(m=>m.month.startsWith(year.year+'-')):allMonths;
            const current=year?{month:year.year,partial:year.partial}:allMonths.find(m=>m.month===month.value);
            indexCache=new Map([...months.map(m=>m.month),month.value].map(p=>[p,indexFor(names,p)]));
            const index=indexCache.get(month.value);
            $('dev-effective-weights').textContent=index.all.map(d=>d.label+': '+fmt(d.effective*100)+'%'+(d.effective?'':' (excluded)')).join(' · ');
            const rows=names.map(name=>({name,i:byPerson.get(name).i,row:byPerson.get(name).months.get(month.value),v:get(name,month.value,key),sortValue:get(name,month.value,sort.value==='focus'?key:sort.value)}));
            rows.sort((a,b)=>a.sortValue==null||b.sortValue==null?(a.sortValue==null&&b.sortValue==null?a.name.localeCompare(b.name):a.sortValue==null?1:-1):
              (order.value==='asc'?a.sortValue-b.sortValue:b.sortValue-a.sortValue)||a.name.localeCompare(b.name));
            const vals=rows.map(r=>r.v).filter(v=>v!=null), total=vals.reduce((s,v)=>s+v,0), med=median(vals), max=Math.max(0,...vals)||1;
            $('dev-context').textContent=(year?year.year+' · '+year.description+' · '+year.firstMonth+' to '+year.lastMonth:current?current.month+(current.partial?' · partial month':' · completed month'):'No reporting period')+' · '+title();
            const cards=$('dev-cards');cards.replaceChildren(card('Selected contributors',names.length),
              card(duration||composite?'Contributors with values':'Selected total',duration||composite?vals.length:vals.length?fmt(total):'n/a'),
              card(duration?'Mean of developer medians':'Mean per contributor',vals.length?fmt(total/vals.length):'n/a'),
              card('Selected contributor median',fmt(med)));
            const incomplete=(key==='commits'&&data.commitMissing>0)||(['comments','peerComments','peerPrs','oci'].includes(key)&&data.discussionMissing>0)||((key.startsWith('work')||composite)&&(!data.workCollected||data.workMissing>0));
            $('dev-coverage-note').textContent=(current?.partial?(year?'Partial year; only the available reporting months are included. ':'Partial month. '):'')+(incomplete?'Some API sources were unavailable; counts are observed lower bounds. ':'')+'Contribution counts are not productivity scores.';
            $('dev-compare-subtitle').textContent=title()+' · '+(current?.month??'No period');
            const host=$('dev-comparison');host.replaceChildren();$('dev-index-legend').replaceChildren();
            if(!names.length)empty(host,'Select at least one contributor.');
            else if(!vals.length)empty(host,'No observed values for this metric and period.');
            else if(chart==='donut'&&total===0)empty(host,'No contribution share: all observed counts are zero.');
            else if(chart==='bar'){
              const bars=el('div','bars');
              rows.forEach(r=>{
                const line=el('div','bar-row');const name=el('span','bar-name',r.name);
                const track=el('div','bar-track');
                if(r.v!=null){
                   if(composite){track.style.display='flex';index.scores.get(r.name).parts.forEach(d=>{if(d.points==null)return;const fill=el('div','bar-fill');fill.style.width=(100*d.points/max)+'%';fill.style.background=dimColors[d.i];fill.title=d.label+': '+fmt(d.points)+' points';track.append(fill);});}
                   else {const fill=el('div','bar-fill');fill.style.width=(100*r.v/max)+'%';fill.style.background=color(r.i);track.append(fill);}
                 }
                if(med!=null){const mark=el('span','median-mark');mark.style.left=(100*med/max)+'%';mark.title='Selected median: '+fmt(med);track.append(mark);}
                track.setAttribute('aria-hidden','true');line.append(name,track,el('span','num',fmt(r.v)));bars.append(line);
              });host.append(bars);if(composite)index.all.forEach(d=>{const item=el('span'),dot=el('span','dot');dot.style.background=dimColors[d.i];item.append(dot,document.createTextNode(d.label+' ('+fmt(d.effective*100)+'%)'));$('dev-index-legend').append(item);});
            }else{
              const layout=el('div','donut-layout'), plot=svg('svg',{viewBox:'0 0 220 220',role:'img','aria-label':title()+' contribution shares; exact values in legend'});
              const circumference=2*Math.PI*77;let offset=0;
              const slices=rows.filter(r=>r.v>0),gap=slices.length>1?Math.min(2,circumference/slices.length/4):0;
              slices.forEach(r=>{const length=r.v/total*circumference,drawn=Math.max(length-gap,0.5);plot.append(svg('circle',{cx:110,cy:110,r:77,fill:'none',stroke:color(r.i),'stroke-width':30,'stroke-dasharray':drawn+' '+(circumference-drawn),'stroke-dashoffset':-offset,transform:'rotate(-90 110 110)'}));offset+=length;});
              plot.append(svg('text',{x:110,y:106,'text-anchor':'middle','font-size':25,'font-weight':600,fill:'currentColor'},fmt(total)),svg('text',{x:110,y:124,'text-anchor':'middle','font-size':11,fill:'currentColor'},'Selected total'));
              const legend=el('div','legend');rows.forEach(r=>{const line=el('div','legend-row'),dot=el('span','dot');dot.style.background=color(r.i);line.append(dot,el('span','',r.name),el('span','num',fmt(r.v)+' · '+(r.v==null?'n/a':fmt(r.v/total*100)+'%')));legend.append(line);});layout.append(plot,legend);host.append(layout);
            }
            $('dev-compare-note').textContent=composite?'Index points; dashed line = median '+fmt(med)+'. 100 = selected mean, not a target. Segment lengths show weighted points.':chart==='bar'?'Dashed reference: selected contributor median '+fmt(med)+'. Bars use a zero baseline.':'Share of selected contributors’ observed counts; not share of overall work.';
            renderTrend(names,key);
            renderHeat(names,key);
            const body=$('dev-table').tBodies[0];body.replaceChildren();
            rows.forEach(r=>{const tr=el('tr');tableCell(tr,'td',r.name);keys.forEach(k=>tableCell(tr,'td',fmt(get(r.name,month.value,k))));
              const dev=r.v==null||med==null||med===0?'n/a':((r.v-med)>=0?'+':'')+fmt((r.v-med)/med*100)+'%';
              tableCell(tr,'td',dev);body.append(tr);});
            if(rows.length){const tr=el('tr');tableCell(tr,'th','Selected median');keys.forEach(k=>tableCell(tr,'td',fmt(median(names.map(n=>get(n,month.value,k)).filter(v=>v!=null)))));tableCell(tr,'td','—');body.append(tr);}
            $('dev-status').textContent=rows.length+' contributor rows · relative deviation is descriptive, not a rating.';
            $('dev-focus-explanation').textContent=title()+': '+definitions[keys.indexOf(key)]+'. Focus vs. median = 100 × (value − selected median) / selected median. n/a if median is zero or missing. '+(duration?'Positive means longer duration.':'Positive means a higher observed value, not better performance.');
            const details=$('dev-breakdowns');details.replaceChildren();
            rows.forEach(r=>{const info=index.scores.get(r.name),section=el('details'),summary=el('summary','',r.name+' — index calculation: '+fmt(info.score));section.append(summary);
              const scroll=el('div','scroll'),table=el('table'),head=el('thead'),tr=el('tr');['Dimension','Observed','Reference mean','Normalized','Effective weight','Weighted points','Coverage'].forEach(h=>tableCell(tr,'th',h));head.append(tr);table.append(head);
              const tb=el('tbody');info.parts.forEach(d=>{const row=el('tr');[d.label,fmt(d.value),fmt(d.mean),fmt(d.normalized),fmt(d.effective*100)+'%',fmt(d.points),!available(d.key)?'Unavailable / incomplete':!d.mean?'No observed mean':!d.requested?'Weight zero':'Included'].forEach(v=>tableCell(row,'td',v));tb.append(row);});table.append(tb);scroll.append(table);section.append(scroll);
              section.append(el('p','muted','Index = '+info.parts.filter(d=>d.points!=null).map(d=>fmt(d.points)).join(' + ')+' = '+fmt(info.score)+' points (display rounded).'));details.append(section);});
          }
          function renderTrend(names,key) {
            const host=$('dev-trend'), legend=$('dev-trend-key');host.replaceChildren();legend.replaceChildren();
            const values=names.flatMap(n=>months.map(m=>get(n,m.month,key))).filter(v=>v!=null);
            if(!names.length||!months.length||!values.length){empty(host,'No trend values for this selection.');return;}
            const w=Math.max(760,months.length*64+96), h=250,left=50,right=w-20,top=16,bottom=206;
            const max=Math.max(0,...values)||1, x=i=>months.length===1?(left+right)/2:left+i*(right-left)/(months.length-1), y=v=>bottom-v/max*(bottom-top);
            const plot=svg('svg',{viewBox:'0 0 '+w+' '+h,role:'img','aria-label':title()+' monthly trend; exact values in heatmap',class:'trend-svg'});
            plot.style.minWidth=w+'px';
            for(let i=0;i<=4;i++){const v=max*i/4,yy=y(v);plot.append(svg('line',{x1:left,x2:right,y1:yy,y2:yy,stroke:'currentColor',opacity:.14}),svg('text',{x:left-8,y:yy+4,'text-anchor':'end','font-size':11,fill:'currentColor'},fmt(v)));}
            months.forEach((m,i)=>{if(m.partial)plot.append(svg('line',{x1:x(i),x2:x(i),y1:top,y2:bottom,stroke:'currentColor','stroke-dasharray':'4 4',opacity:.35}));plot.append(svg('text',{x:x(i),y:224,'text-anchor':'middle','font-size':10,fill:'currentColor'},m.month+(m.partial?'*':'')));});
            names.forEach(n=>{const i=byPerson.get(n).i,c=color(i);let path='',previous=false;
              months.forEach((m,j)=>{const v=get(n,m.month,key);if(v==null){previous=false;return;}path+=(previous?' L':' M')+x(j)+' '+y(v);previous=true;});
              if(path)plot.append(svg('path',{d:path,fill:'none',stroke:c,'stroke-width':2,'stroke-dasharray':['','6 3','2 3','9 3 2 3'][Math.floor(i/palette.length)%4]}));
              months.forEach((m,j)=>{const v=get(n,m.month,key);if(v==null)return;const point=svg('circle',{cx:x(j),cy:y(v),r:3,fill:c});point.append(svg('title',{},n+' · '+m.month+': '+fmt(v)));plot.append(point);});
              const item=el('span'),dot=el('span','dot');dot.style.background=c;item.append(dot,document.createTextNode(n));legend.append(item);
            });host.append(plot);
          }
          function renderHeat(names,key) {
            const host=$('dev-heat');host.replaceChildren();if(!names.length||!months.length){empty(host,'No contributors selected.');return;}
            const values=names.flatMap(n=>months.map(m=>get(n,m.month,key))).filter(v=>v!=null),max=Math.max(0,...values)||1;
            const table=el('table'),head=el('thead'),tr=el('tr');tableCell(tr,'th','Contributor');months.forEach(m=>tableCell(tr,'th',m.month+(m.partial?'*':'')));head.append(tr);table.append(head);
            const body=el('tbody');names.forEach(n=>{const row=el('tr');tableCell(row,'td',n);months.forEach(m=>{const v=get(n,m.month,key),cell=tableCell(row,'td',null,'heat-cell'),value=el('span','',fmt(v));
              if(v!=null&&v>0){const strength=Math.round(v/max*65);value.style.background='color-mix(in srgb, var(--accent) '+strength+'%, var(--surface))';}
              cell.append(value);});body.append(row);});table.append(body);host.append(table);
          }
          boxes.forEach(b=>b.addEventListener('change',render));
          $('dev-all').addEventListener('click',()=>{boxes.forEach(b=>b.checked=true);render();});
          $('dev-none').addEventListener('click',()=>{boxes.forEach(b=>b.checked=false);render();});
          $('dev-search').addEventListener('input',e=>{const q=e.target.value.toLocaleLowerCase();boxes.forEach((b,i)=>b.parentElement.hidden=!data.people[i].toLocaleLowerCase().includes(q));});
          $('dev-bar').addEventListener('click',()=>{chart='bar';render();});
          $('dev-donut').addEventListener('click',()=>{if(!['medianMergeDays','oci'].includes(metric.value)){chart='donut';render();}});
          [metric,month,order,sort,...dimensions.map(d=>$('weight-'+d.key))].forEach(e=>e.addEventListener('change',render));$('dev-reset-weights').addEventListener('click',()=>{dimensions.forEach(d=>$('weight-'+d.key).value=d.weight);render();});render();
        })();
        </script>
        """;
}
