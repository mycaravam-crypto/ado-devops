# Developer contribution metrics

Opt in to the developer section of the existing HTML dashboard or its JSON output:

    ado metrics --area "Product\ALPHA" --months 12 --developers --output metrics.html
    ado metrics --scope repository --repo backend --months 12 --developers --format json

The section follows the existing Area Path/repository PR scope and UTC calendar months. Select a month, contributor and metric, then compare observed counts or elapsed duration using the sortable table and relative bars. The current month is partial. All months displays developer-month rows, not period totals.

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

The existing output is unchanged unless the flag is supplied. The HTML requires no external scripts or network connection.
