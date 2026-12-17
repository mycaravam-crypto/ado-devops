# Developer contribution metrics

Use the standalone interactive developer dashboard or dedicated JSON output:

    ado metrics --area "Product\ALPHA" --months 12 --developers --output metrics.html
    ado metrics --scope repository --repo backend --months 12 --developers --format json

The dashboard follows the existing Area Path/repository PR scope and UTC calendar months. It skips test coverage, story readiness and test plan collection. 

Select a comparison month, focus KPI and any number of developers. The bar or donut chart compares that month; the line chart and heatmap span all report months using the same KPI and developer selection. Duration is bar-only because it is not additive. The latest completed month is selected initially (or the only available month). The current month is marked partial. Selected median is the median of selected developer-month values, not a pooled PR median. JSON uses `ado.developer-metrics/v1` and contains scope, timeline and the `developers` summary; it does not contain general report metrics or PR inventory.

| KPI | Event and attribution |
| --- | --- |
| Opened PRs | PR creation, original PR author |
| Merged PRs | Completed PR closure, original PR author |
| Abandoned PRs | Abandoned PR closure, original PR author |
| Commits | Unique repository/SHA across scoped PRs, Git author date |
| Comments | Nondeleted text comments, publication date, comment author |
| Peer comments | Comments on PRs with a different identifiable author |
| Peer PRs discussed | Distinct other-author PRs commented on that month |
| Median merge days | Median creation-to-completion elapsed days, valid dates only |

Missing commit/thread sources are reported separately and counts are observed lower bounds, never evidence of inactivity. Missing dates/identities are excluded and counted. Identity IDs are preferred, exact unique-name/email aliases may join Git and ADO identities, unmatched Git identities and name-only ADO identities are marked unverified. Git authors without email are not attributed. No raw email or comment body is exported by the developer summary. Display-name collisions are disambiguated within the report.

This is not an authoritative team roster, attendance or productivity measure. Months without observed events are zero-filled for contributors observed elsewhere in the period. Commit history includes only commits returned by scoped PRs, not direct pushes or every branch. Comments on old PRs excluded by the existing candidate filter are not captured. Deleted and system comments are excluded; automation posting text may remain. Reviewer votes lack reliable historical event timestamps and are deliberately not counted as monthly review completions. No composite score or automatic individual performance decision is supported. Consider role, allocation, leave, task complexity and non-PR contributions independently. Restrict access to authorized readers and apply retention rules to named reports.

The standard report remains unchanged without the flag. Developer mode is a separate report, not a section in the standard report. The HTML requires no external scripts or network connection.
