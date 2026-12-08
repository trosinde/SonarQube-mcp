# mcp-adapter Specification

## Purpose
Serves the SonarQube tools to MCP clients over stdio with compact, actionable answers.

## Requirements

### Requirement: Stdio server
`sonar-mcp.exe --stdio` SHALL speak MCP over stdin/stdout and SHALL write diagnostics only to stderr. The server SHALL announce the `tools` capability with `listChanged` and SHALL send instructions that name the configured instances and the recommended order of the tools.

#### Scenario: Initialize
- **WHEN** a client sends `initialize`
- **THEN** the answer names the server `sonar-mcp` and its instructions mention `sonar_overview`

#### Scenario: Clean stdout
- **WHEN** the server runs
- **THEN** every line on stdout is a JSON-RPC message

### Requirement: Tool answers
Every tool answer SHALL start with a one-line summary followed by compact JSON with English field names and without null values, empty strings, empty lists or empty objects. Tool errors SHALL be tool results with `isError`, not protocol errors, and SHALL say what to do.

#### Scenario: Error as result
- **WHEN** `sonar_overview` is called with `instance="NOPE"`
- **THEN** the result has `isError` and the text "Unknown instance “NOPE”. Configured: PROD."

### Requirement: Instance selection
Tools that talk to SonarQube SHALL take an optional `instance` parameter. Without it the default instance SHALL be used, or the only instance when exactly one is configured. Without any instance the error SHALL say to add one in SonarQube MCP Manager or with `sonar-mcp instance add`.

#### Scenario: No instance configured
- **WHEN** no instance exists and `sonar_overview` is called
- **THEN** the error contains "add one in SonarQube MCP Manager"
