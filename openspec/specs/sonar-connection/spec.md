# sonar-connection Specification

## Purpose
Defines SonarQube instances, stores their tokens safely and detects what each instance supports.

## Requirements

### Requirement: Instances without secrets
An instance SHALL consist of name, base URL, default flag, optional token expiry, detected version and edition, hidden projects and write switches, stored in `instances.json` under the data root. Only HTTPS URLs SHALL be accepted unless plain HTTP was confirmed explicitly for the instance.

#### Scenario: HTTP needs confirmation
- **WHEN** an instance with `http://` is added without `--allow-http`
- **THEN** it is refused with a message that names `--allow-http`

### Requirement: Token storage
Tokens SHALL be stored only DPAPI-encrypted for the current Windows user and SHALL never appear in `instances.json`, logs, tool results or client configurations. A stored token SHALL not be readable again through any tool. Where DPAPI is not available the token SHALL be taken from the environment variable `SONARMCP_TOKEN_<INSTANCE>`. Error texts SHALL be scrubbed of tokens and Authorization values.

#### Scenario: Missing token
- **WHEN** an instance has no token and a tool is called
- **THEN** the error names the instance and `set-token`, and the audit result is "token missing"

### Requirement: Version and edition detection
The server SHALL detect version (`api/server/version`) and edition (`api/navigation/global`) of an instance at its first use per process and in `sonar-mcp instance test`, and SHALL store them in `instances.json`.

#### Scenario: New version scheme
- **WHEN** an instance reports `2025.1.0.102418`
- **THEN** it uses the five MQR severities and the `accept` transition

#### Scenario: Not SonarQube
- **WHEN** `api/server/version` answers with HTML
- **THEN** the test fails with a message that asks to check the URL

### Requirement: Capabilities from version
From the version the server SHALL derive: severity model `mqr` from 10.2 (else `legacy`); severities BLOCKER, HIGH, MEDIUM, LOW, INFO from 10.8, HIGH, MEDIUM, LOW for 10.2–10.7 and BLOCKER, CRITICAL, MAJOR, MINOR, INFO before; the `issueStatuses` filter and the `accept` transition from 10.4 (`wontfix` before).

#### Scenario: Legacy server
- **WHEN** an instance reports `9.9.4.87374`
- **THEN** its model is `legacy` and its accept transition is `wontfix`

### Requirement: Capabilities from edition
Applications SHALL be available from Developer Edition and Portfolios from Enterprise Edition; with an unknown edition neither SHALL be offered.

#### Scenario: Developer Edition
- **WHEN** an instance reports edition `developer`
- **THEN** Applications are available and Portfolios are not

### Requirement: Unified model
Categories SHALL always be Security, Reliability and Maintainability (Vulnerability → Security, Bug → Reliability, Code Smell → Maintainability). Severities SHALL be returned as the instance names them, together with `severityModel`; they SHALL NOT be converted between models.

#### Scenario: Legacy severity on a modern server
- **WHEN** `severity=["CRITICAL"]` is given for a 10.8 instance
- **THEN** the error lists BLOCKER, HIGH, MEDIUM, LOW, INFO and the model `mqr`

### Requirement: HTTP behaviour
Requests SHALL be GET only, with Basic authentication, gzip and keep-alive, at most 4 in parallel per instance, a 30-second timeout and one retry on 429 or 503 after the announced wait (at most 10 s). 401 SHALL mark the instance's token as rejected until the next successful call.

#### Scenario: Retry
- **WHEN** SonarQube answers 503 with `Retry-After: 3` and then 200
- **THEN** the call succeeds after one retry
