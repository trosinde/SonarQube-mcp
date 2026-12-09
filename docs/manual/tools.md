# Tools

The tools are built for **numbers first, details on request**. Every answer starts with a one-line
summary, followed by compact JSON. Severities appear as your server names them (`severityModel`:
`mqr` or `legacy`, see [versions](versions.md)).

Common parameters:

| Parameter | Meaning |
|---|---|
| `instance` | Instance name; default instance if omitted |
| `projects` | Project keys or names; a single entry that is no exact key is used as search text; all visible projects if omitted |
| `branch` / `pullRequest` | Branch name or pull request ID instead of the main branch (needs exactly one project) |
| `category` | `Security`, `Reliability`, `Maintainability` (legacy names Vulnerability, Bug, Code Smell are accepted) |
| `severity` | As the instance names them, e.g. `BLOCKER`, `HIGH` |

## sonar_overview

Severity × category matrix per project and in total. Only counts (facets, one request per project and
category), cached for 5 minutes.

*Prompt:* “Show the SonarQube matrix for all projects.”

```text
3 projects, 9 open findings; most severe: Security × BLOCKER 3
{"instance":"PROD","severityModel":"mqr","total":{"Security":{"BLOCKER":3,"HIGH":1,"total":4},…},"projects":[…]}
```

The Manager's page **Projects** shows the same matrix for one project:

![Projects](images/projects.png)

Extra parameter `branches`: `main` (default), `all` (matrix per branch, newest first) or a list of names.
With the MQR model an issue with impacts in two categories counts in both rows.

## sonar_list_branches

Branches with quality gate and analysis date; `includePullRequests: true` adds the pull requests.

## sonar_findings_by_rule

Which rules, how many findings, in which projects and how many files – sorted by severity, then count.
`limit` (default 50) caps the list.

*Prompt:* “Which kinds of security problems do we have in SHOP?”

```text
8 open findings in 4 rules, 4 files
{"rules":[{"key":"java:S2077","name":"Formatting SQL queries is security-sensitive","severity":"BLOCKER","count":4,"files":3,"projects":{"SHOP":3,"OPS":1}},…]}
```

SonarQube counts files only with a project filter: for more than 50 projects without `projects` the
file counts are left out and a note says so.

## sonar_analyze_rule

All findings of one rule with the code around them, grouped by file, and the rule description once.
Large results come in pages (about 60,000 characters each; `page` parameter). `contextLines` (default 5,
max 20) sets the lines before and after each finding.

*Prompt:* “Analyse all findings of java:S2077 in SHOP and tell me which ones are real.”

```text
4 open findings of rule java:S2077 (Formatting SQL queries is security-sensitive) in 3 files; page 1/1 with 4
{"rule":{…,"description":"## Why is this an issue?…"},"files":[{"path":"src/main/java/shop/Db.java","findings":[{"key":"AX1","line":10,…}],
 "code":"  9 |     public List<Order> find(String id) {\n>10 |         String q = \"SELECT * FROM orders WHERE id = \" + id;\n…"}]}
```

`>` marks the finding line.

## sonar_get_finding

One finding in detail: more code (`contextLines`, default 10, max 50), comments, change history, rule.

*Prompt:* “Show finding AX1 with its history.”

## sonar_list_instances and ping

`sonar_list_instances` lists instances, version, edition and token state (never the token). `ping`
checks that the MCP server runs; it does not contact SonarQube.

## Limits

- SonarQube returns at most 10,000 findings per query; the answer says so when the limit is reached.
- Code and rule texts are only loaded by `sonar_analyze_rule` and `sonar_get_finding`.
- At most 4 requests run in parallel per instance; one retry on 429/503.
