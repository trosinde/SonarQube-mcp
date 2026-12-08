# caching Specification

## Purpose
Keeps the data load on SonarQube and in the AI context small: rule texts on disk, project data in memory, read-only access.

## Requirements

### Requirement: Rule cache
Rule descriptions SHALL be cached as files under `cache\rules\` (one folder per instance URL), shared by all AI sessions of the user, for 24 hours (configurable). A failed request SHALL not be cached.

#### Scenario: Shared cache
- **WHEN** a rule text was loaded by one tool call
- **THEN** later calls, also from other sessions, use it without a request until it expires

### Requirement: Memory caches
Project list, matrices and branch lists SHALL be kept in the memory of the server process for 5 minutes (configurable); concurrent requests for the same entry SHALL share one load. The audit record SHALL mark answers served at least partly from the cache.

#### Scenario: Repeated overview
- **WHEN** `sonar_overview` is called twice within 5 minutes
- **THEN** the second call sends no request to SonarQube and the log marks a cache hit

### Requirement: Read only
In Phase 1 no code SHALL call a writing endpoint (`add_comment`, `do_transition`, `bulk_change`, `set_*`) or a non-GET HTTP method. A test SHALL check the sources for this.

#### Scenario: Guard
- **WHEN** the tests run
- **THEN** `ReadOnlyGuardTests` finds no writing call in `src/`
