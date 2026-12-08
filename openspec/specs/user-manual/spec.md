# user-manual Specification

## Purpose
Tells users how to install, set up and use the SonarQube MCP Server and how to fix its errors.

## Requirements

### Requirement: User manual
The repository SHALL contain a user manual in English under `docs/manual/` covering installation and client registration, instances and tokens (token type and rights, CLI, data folder, `config.json`), every tool with parameters and examples, permissions and approval with the audit log, the differences between SonarQube versions and editions, and every error message with cause and fix. Screenshots of the Manager SHALL come from the real app once it exists.

#### Scenario: Error message
- **WHEN** a user sees "Token for instance PROD rejected (401)"
- **THEN** the troubleshooting chapter names the cause and the command to replace the token
