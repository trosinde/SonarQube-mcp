# Design

## Decisions

**Matrix.** Three facet-only searches per project (one per category, `ps=1`, facet impactSeverities or
severities) run in parallel; no finding is transferred. An issue with impacts in two categories counts in both rows.

**Grouping by rule.** One search with facet `rules` for exact totals, one per severity for the breakdown and
sorting, then per shown rule one search with facets `projects` and `files`. Rule names come from the rule
cache. Without a project filter and without blocked/hidden projects, searches run without a `projects`
parameter; otherwise project keys go in chunks of 50.

**Bulk analysis.** All findings of the rule (pages of 500, at most 10,000) sorted by file and line, grouped by
file, then split into pages by an *estimated* size (≈90 characters per code line and per finding) so page
boundaries are stable without fetching code. For the requested page, code is fetched per file with
`api/sources/lines`; windows closer than 200 lines share one request. The rule description is sent on page 1
only. Budget 60,000 characters (config.json).

**Branches.** `branch`/`pullRequest` with several projects is refused for the rule tools (one project needed);
`sonar_overview` evaluates per project. An unknown branch is answered with the project's branch list.
