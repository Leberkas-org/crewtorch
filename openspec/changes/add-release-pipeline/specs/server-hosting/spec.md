# Spec Delta

## Purpose

Lets a person with basic Docker knowledge run a safe server and bring it back after a failure.

## ADDED Requirements

### Requirement: Example setup
The system SHALL provide an example setup that starts the server and its database behind Traefik after filling in the documented settings.

#### Scenario: New owner
- **WHEN** an owner sets the domain and the admin's SteamID64 and starts the example
- **THEN** the server is healthy and reachable through HTTPS

### Requirement: Safe defaults
The system SHALL run the server without root rights and MUST NOT expose the database outside the setup.

#### Scenario: Port scan
- **WHEN** somebody scans the host after the example setup was started
- **THEN** the setup exposes no database port

### Requirement: Backup and restore
The system SHALL provide tested instructions for backing up and restoring a server.

#### Scenario: Restore on a new host
- **WHEN** an owner follows the instructions on an empty host
- **THEN** all worlds and versions are back and the data check reports no problem

### Requirement: Updating
The system SHALL keep all data when an owner changes from one released server version to the next.

#### Scenario: Next version
- **WHEN** an owner starts a newer image with the existing data
- **THEN** groups, worlds and versions are unchanged
