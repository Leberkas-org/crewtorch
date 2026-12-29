# Spec Delta

## Purpose

Keeps earlier states of a shared world so that a bad save, a mistake or a wrong choice can be undone.

## ADDED Requirements

### Requirement: Versions never change
The system SHALL keep every version's files, author, time, game build and parent version unchanged after it is stored.

#### Scenario: New progress
- **WHEN** a host uploads new progress
- **THEN** a new version is created and no stored version is edited

### Requirement: One version per run
The system SHALL keep the newest upload of each run, where a run lasts from starting the game to closing it.

#### Scenario: Several autosaves in one run
- **WHEN** a host uploads twelve saves in one run
- **THEN** only the last of them remains in the history

#### Scenario: Several runs in one session
- **WHEN** a host plays three times without handing the world back
- **THEN** the history contains one version for each of the three runs

### Requirement: Retention
The system SHALL keep the last 10 runs and keep side copies for 30 days, with both numbers configurable by the server owner.

#### Scenario: Eleventh run
- **WHEN** an eleventh run is stored and the oldest one is not pinned
- **THEN** the oldest run is removed

#### Scenario: Old side copy
- **WHEN** a side copy is older than 30 days and not pinned
- **THEN** it is removed

### Requirement: Protected versions
The system MUST NOT remove the head or a pinned version through retention.

#### Scenario: Pinned version is old
- **WHEN** a pinned version falls outside the retention limits
- **THEN** it stays available

### Requirement: Restore
The system SHALL let any member make a copy of an old version the new head when nobody is hosting.

#### Scenario: Restore an earlier run
- **WHEN** a member restores an earlier version of a free world
- **THEN** a new version with the same files becomes the head and the previous head stays in the history

#### Scenario: World is being hosted
- **WHEN** a member tries to restore while somebody is hosting
- **THEN** the restore is refused and names the host

#### Scenario: Head changed while choosing
- **WHEN** the head changes between showing the history and restoring
- **THEN** the restore is refused and the history is shown again with the new head

### Requirement: Pinning
The system SHALL let any member pin and unpin a version.

#### Scenario: Unpin
- **WHEN** a member unpins a version outside the retention limits
- **THEN** the version is removed the next time retention runs

### Requirement: Deleting versions
The system SHALL let only admins delete a version, and MUST refuse to delete the head.

#### Scenario: Admin deletes an old version
- **WHEN** an admin deletes a version that is not the head
- **THEN** it disappears from the history

#### Scenario: Head is selected
- **WHEN** an admin tries to delete the head
- **THEN** the request is refused
