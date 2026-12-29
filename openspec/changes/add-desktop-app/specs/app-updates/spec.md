# Spec Delta

## Purpose

Keeps every player's app current without interrupting a session or risking a save.

## ADDED Requirements

### Requirement: Checking for updates
The system SHALL check for a new version at start and once a day.

#### Scenario: No connection
- **WHEN** the update source cannot be reached
- **THEN** the app keeps working and tries again later

### Requirement: Never during a session
The system MUST NOT install an update while a world is hosted or a transfer is running.

#### Scenario: Update arrives while hosting
- **WHEN** an update is ready while the player is hosting
- **THEN** it is installed only after the world was handed back

### Requirement: Player decides about the restart
The system SHALL ask before it restarts to install an update.

#### Scenario: Later
- **WHEN** the player chooses to install later
- **THEN** the update is installed the next time the app starts and no world is hosted

### Requirement: Data survives updates
The system SHALL keep sign-in, settings, library copies and open decisions across updates.

#### Scenario: Open mismatch
- **WHEN** the app updates while a mismatch is waiting for a choice
- **THEN** the same question is open after the update
