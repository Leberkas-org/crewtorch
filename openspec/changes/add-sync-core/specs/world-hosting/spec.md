# Spec Delta

## Purpose

Makes sure that at most one person at a time continues a shared world, and that only people decide when hosting passes to somebody else.

## ADDED Requirements

### Requirement: One hosting session per world
The system SHALL allow at most one hosting session per world at any time.

#### Scenario: World is free
- **WHEN** a member asks to host a world that nobody is hosting
- **THEN** the member gets the hosting session and the current head version

#### Scenario: World is taken
- **WHEN** a member asks to host a world that somebody else is hosting
- **THEN** the request is refused and names the current host

#### Scenario: Two members ask at the same time
- **WHEN** two members ask to host the same free world at the same moment
- **THEN** exactly one gets the session and the other is told who has it

### Requirement: Sessions never expire
The system MUST NOT end a hosting session because of time, a lost connection or a crash.

#### Scenario: Host stays offline
- **WHEN** a host has been offline for a week and nobody took over
- **THEN** the session still belongs to that host

### Requirement: Only the session holder moves the shared world forward
The system SHALL accept a new head version during a session only from the session holder and only if it is based on the current head.

#### Scenario: Holder uploads a save
- **WHEN** the session holder commits a version based on the head
- **THEN** that version becomes the head

#### Scenario: Former holder uploads a save
- **WHEN** a former host commits a version as head after losing the session
- **THEN** the head does not change and the commit is refused as no longer hosting

### Requirement: Takeover by members
The system SHALL let any member take over a session when the host is offline, or online with the game closed and nothing left to download or upload.

#### Scenario: Host is offline
- **WHEN** a member confirms the takeover of a world whose host is offline
- **THEN** the member holds a new session and the head is the old host's last uploaded version

#### Scenario: Host is still busy
- **WHEN** a member without admin rights tries to take over while the online host is preparing, playing or uploading
- **THEN** the takeover is refused and names what the host is doing

#### Scenario: Host status is not known yet
- **WHEN** a member without admin rights tries to take over while the host's status is unknown
- **THEN** the takeover is refused and the member is asked to try again shortly

### Requirement: Admins can end any session
The system SHALL let a group admin end a session at any time.

#### Scenario: Admin ends an active session
- **WHEN** an admin ends the session of a host who is playing
- **THEN** the session ends and the last uploaded version stays the head

### Requirement: Handing back
The system SHALL end a session on the holder's request only when the version named in the request is the current head.

#### Scenario: Everything is uploaded
- **WHEN** the holder hands back and names the current head
- **THEN** the session ends and the world is free

#### Scenario: Nothing was played
- **WHEN** the holder hands back without having uploaded a version
- **THEN** the session ends and the head is unchanged

#### Scenario: Last save is missing
- **WHEN** the holder hands back and names a version the server does not have as head
- **THEN** the request is refused and the session stays open

### Requirement: Repeated requests are safe
The system SHALL give the same answer when an accepted request with the same ID is repeated, without applying it twice. A refused request changes nothing and is checked again when it is repeated.

#### Scenario: Answer was lost
- **WHEN** the holder repeats a commit because the first answer never arrived
- **THEN** the answer is the same and the history contains the version once
