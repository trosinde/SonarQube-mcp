# Tasks

## 1. Client

- [x] 1.1 Typed `ISonarClient` and `SonarClient` (issues, rules, sources, branches, pull requests, changelog, projects) with MQR/legacy translation; verify `SonarClientContractTests`
- [x] 1.2 HTML to text for rule descriptions and source lines; verify `SonarClientContractTests.Rule_description_sections_become_plain_text`

## 2. Tools

- [x] 2.1 `sonar_overview` with branches; verify `OverviewTests`
- [x] 2.2 `sonar_list_branches`; verify `OverviewTests.List_branches_with_pull_requests`
- [x] 2.3 `sonar_findings_by_rule`; verify `FindingToolTests.Rules_sorted_by_severity_then_count_with_projects_and_files`
- [x] 2.4 `sonar_analyze_rule` with paging; verify `FindingToolTests.Analyze_rule_*`
- [x] 2.5 `sonar_get_finding`; verify `FindingToolTests.Get_finding_*`

## 3. Caches

- [x] 3.1 Rule cache on disk, memory caches; verify `CacheTests`, `OverviewTests.Second_call_is_served_from_the_cache`
- [x] 3.2 Read-only guard; verify `ReadOnlyGuardTests`
- [x] 3.3 End-to-end over stdio against a simulated SonarQube; verify manual smoke test (all tools OK)
