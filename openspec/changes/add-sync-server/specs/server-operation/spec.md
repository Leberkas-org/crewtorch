# Spec Delta

## Purpose

Gives a server owner what they need to run, protect and restore a server without knowing its internals.

## ADDED Requirements

### Requirement: Checked configuration
The system SHALL read its settings from environment variables and refuse to start when a required setting is missing or invalid.

#### Scenario: Public URL is missing
- **WHEN** the server starts without its public URL
- **THEN** it stops with a message that names the setting

### Requirement: Health check
The system SHALL report whether it can serve requests, including whether the database answers.

#### Scenario: Database is down
- **WHEN** the database does not answer
- **THEN** the health check reports a failure

### Requirement: Data check
The system SHALL offer a command that reports every version with missing or damaged data.

#### Scenario: Incomplete backup
- **WHEN** the command runs on restored data that lacks parts of a version
- **THEN** it names the world and version and ends with an error code

### Requirement: Compatible versions
The system SHALL refuse to let an app below the minimum version start hosting, and MUST still accept its uploads, side copies and hand back.

#### Scenario: Server is updated during a session
- **WHEN** the server requires a newer app while an older app is hosting
- **THEN** the older app can upload its last save and hand the world back

### Requirement: No secrets in logs
The system MUST NOT write tokens, one-time codes or invite links to its logs.

#### Scenario: Request fails
- **WHEN** a request with a token fails with an unexpected error
- **THEN** the log contains the error and no part of the token
