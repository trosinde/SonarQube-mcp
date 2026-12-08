# SonarQube versions

The server detects version and edition on first contact (`api/server/version`, `api/navigation/global`)
and adapts its requests. Checked against the Web API source and tested nightly against the Community Build
and 9.9 LTA in containers (`integration.yml`) and a simulator for every variant.

| Version | Model | Severities | Open filter | Accept |
|---|---|---|---|---|
| 9.9 – 10.1 | legacy | BLOCKER, CRITICAL, MAJOR, MINOR, INFO; types Vulnerability, Bug, Code Smell | `resolved=false` | Won't fix |
| 10.2 – 10.3 | mqr | HIGH, MEDIUM, LOW per category (impacts) | `resolved=false` | Won't fix |
| 10.4 – 10.7 | mqr | HIGH, MEDIUM, LOW | `issueStatuses=OPEN,CONFIRMED` | Accept |
| 10.8 and newer, 2025.x, Community Build 25.x/26.x | mqr | BLOCKER, HIGH, MEDIUM, LOW, INFO | `issueStatuses=OPEN,CONFIRMED` | Accept |

Legacy types are shown in the three categories: Vulnerability → Security, Bug → Reliability,
Code Smell → Maintainability. Security hotspots are not findings and are not counted.

## Editions

| Edition | Branches and pull requests | Applications | Portfolios |
|---|---|---|---|
| Community / Community Build | main branch only | – | – |
| Developer | yes | yes | – |
| Enterprise, Data Center | yes | yes | yes |

Applications and portfolios are used from Phase 3 on.

## Known limits of the Web API

- At most 10,000 findings per query and 500 per page.
- The file facet needs a project filter.
- Facets return at most 100 values; file counts then show “100+”.
