# Developer contribution metrics

Use the standalone interactive developer dashboard or dedicated JSON output:

    ado metrics --area "Product\ALPHA" --months 12 --developers --output metrics.html
    ado metrics --scope repository --repo backend --months 12 --developers --format json

The dashboard follows the existing Area Path/repository PR scope and UTC calendar months. Work item history is collected independently of PRs in Area Path mode. Repository mode uses work items linked to scoped PRs. It skips test coverage, story readiness and test plan collection. 

Select a comparison month or calendar year, focus KPI and any number of developers. The bar or donut chart compares the selected period. In year mode, the monthly line chart and heatmap show only months from that year; in month mode they span the entire reporting window. The latest completed month is selected initially (or the only available month).

Annual counts sum observed events, peer PR counts deduplicate across months, and annual median duration is calculated from original merged PR durations, not monthly medians. A year is partial if fewer than 12 of its months are included or its last month is still in progress. Use `--months 24` or `--months 36` to include additional calendar years.

Duration is bar-only because it is not additive. The current month is marked partial. Selected median is the median of selected developer-period values, not a pooled PR median.

JSON uses `ado.developer-metrics/v1` and contains scope, timeline and the `developers` summary: monthly `rows` and annual `yearRows`, where the existing `month` field holds YYYY for annual rows. It does not contain general report metrics or PR inventory.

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

This is not an authoritative team roster, attendance or productivity measure. Months without observed events are zero-filled for contributors observed elsewhere in the period. Commit history includes only commits returned by scoped PRs, not direct pushes or every branch. Comments on old PRs excluded by the existing candidate filter are not captured. Deleted and system comments are excluded; automation posting text may remain. Reviewer votes lack reliable historical event timestamps and are deliberately not counted as monthly review completions.

The descriptive composite contribution index is not a productivity score and must not be used for automatic individual performance decisions. Consider role, allocation, leave, task complexity and non-PR contributions independently. Restrict access to authorized readers and apply retention rules to named reports.

The standard report remains unchanged without the flag. Developer mode is a separate report, not a section in the standard report. The HTML requires no external scripts or network connection.


## Work item contribution metrics

| KPI | Definition |
| --- | --- |
| Created | Distinct work items by creation author and date |
| Updated | Distinct items with changes to substantive fields, attributed to revision author |
| History discussions | Nonempty changed System.History revision entries; a proxy, not a complete comment count |
| Interacted | Union of created, updated and discussed item IDs per contributor and period |
| Resolved / closed | Transitions into configured state sets |
| Reopened | Transitions from closed to neither closed nor resolved |
| Revisions | All recorded revisions, including creation and technical changes |

Area scope uses the current Area Path and descendants, including items without PR links. Items moved out of the area, deleted, inaccessible, or not returned by WIQL are not captured. Repository scope uses links on scoped PRs, not an exhaustive repository work item inventory. Historical activity is attributed within the current scope; historical Area Path membership is not reconstructed. Annual distinct item counts are deduplicated.

Use comma-separated `--workitem-types`, `--resolved-states` and `--closed-states` to configure the current item type filter and lifecycle state sets. Defaults are all types, Resolved, and Closed/Done. Substantive changes include title, description, state, assignment, area, iteration, tags, priority, acceptance criteria and common test/bug fields. Custom fields are not included.

Revision history is read with paged REST calls and bounded concurrency. Unavailable sources are reported; observed partial counts are lower bounds. No raw revision content or email is exported. History discussion coverage depends on the server/process and is not equivalent to a dedicated comments API.

## Overall Contribution Index (oci/v1)

Delivery (merged PRs), collaboration (distinct peer PRs discussed), and work item interaction (distinct interacted items) have equal default weights. For each period and selected cohort, normalize a dimension as 100 × observed value / cohort mean. Multiply by the effective weight and sum to obtain the index. Exclude dimensions with zero means, unavailable sources or zero weights for the entire cohort and redistribute remaining weights proportionally.

100 index points is the cohort mean, not a target. The dashed line is the median of individual indices. Relative deviation is 100 × (value − median) / median, or n/a if the median is zero or missing. Donut shares for raw KPIs are counts divided by the selected total, not median deviations.

The offline HTML supports configurable weights, clickable sorting, selected median rows and per-contributor calculation breakdowns. Monthly trends are normalized separately each month; changes are relative, not absolute growth. JSON retains v1 and adds raw work item KPIs, coverage, index methodology and default full-cohort period indices. The index is descriptive, not an individual performance rating.
