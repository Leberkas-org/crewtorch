# Spec Delta

## Purpose

Stores save files so that every version can be returned exactly as it was uploaded, even over poor connections.

## ADDED Requirements

### Requirement: Complete versions only
The system SHALL make a version visible only when all its data is stored and matches its hashes.

#### Scenario: Data is missing
- **WHEN** a version is committed while some of its data is not stored
- **THEN** the commit is refused and lists what is missing

#### Scenario: Data is damaged
- **WHEN** uploaded data does not match its hash
- **THEN** it is refused and not stored

### Requirement: Exact return
The system SHALL return files byte for byte as they were uploaded.

#### Scenario: Round trip
- **WHEN** a member downloads a version
- **THEN** the hash of every file equals the hash from the upload

### Requirement: Small requests
The system SHALL need no request or answer body larger than 4 MB plus overhead to move a save.

#### Scenario: Large save
- **WHEN** a member uploads a 300 MB save
- **THEN** it is transferred in parts of at most 4 MB

### Requirement: Resuming
The system SHALL let an interrupted transfer continue without sending stored parts again.

#### Scenario: Connection drops
- **WHEN** an upload stops after 6 of 8 parts and starts again
- **THEN** only the missing 2 parts are sent

### Requirement: Separate storage per group
The system MUST NOT reveal to one group whether another group has stored the same data.

#### Scenario: Same file in two groups
- **WHEN** a member asks which parts are missing and only another group has them
- **THEN** they are reported as missing

### Requirement: Cleanup
The system SHALL remove data that no version uses after at least 24 hours without use.

#### Scenario: Upload in progress
- **WHEN** cleanup runs while a member uploads parts for a version that is not committed yet
- **THEN** none of those parts is removed

### Requirement: Limits
The system SHALL enforce a largest version size (default 1 GB) and a storage limit per group (default 20 GB), and MUST NOT delete old versions to make room.

#### Scenario: Group is full
- **WHEN** a group has reached its limit
- **THEN** starting to host and adding worlds are refused with the reason

#### Scenario: Group fills up during a session
- **WHEN** the limit is reached while somebody is hosting
- **THEN** that session's uploads and side copies are still accepted, up to four times the largest version size above the limit

#### Scenario: Unfinished uploads
- **WHEN** a member uploads parts without end and never commits a version
- **THEN** no more parts are accepted once the group is that far above its limit
