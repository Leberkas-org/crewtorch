# Spec Delta

## Purpose

Shows a group what is happening right now, so nobody starts a second copy of a world by accident.

## ADDED Requirements

### Requirement: Live updates
The system SHALL tell connected members about changes to hosting, versions, members and worlds without them having to refresh.

#### Scenario: Somebody starts hosting
- **WHEN** a member starts hosting
- **THEN** other connected members see it within 2 seconds

#### Scenario: Reconnect
- **WHEN** a member reconnects after missing changes
- **THEN** the member receives the current state

### Requirement: Host details
The system SHALL show the host's activity, and the player count and time of the last finished save when the game provides them.

#### Scenario: Friends join
- **WHEN** the host's app reports three players
- **THEN** the other members see three players

#### Scenario: Game gives no details
- **WHEN** the host's app cannot read the player count
- **THEN** the world is shown as hosted without a player count

### Requirement: Offline hosts
The system SHALL show a host as offline after 90 seconds without contact, with the time of the last contact.

#### Scenario: Host loses connection
- **WHEN** the host's app has not answered for 90 seconds
- **THEN** members see the host as offline and the session stays with the host

### Requirement: Unknown hosts after a server start
The system SHALL show a host as unknown, not offline, for the first 2 minutes after a server start until that host reconnects.

#### Scenario: Server restarts while somebody plays
- **WHEN** the server restarts and the host's app has not reconnected yet
- **THEN** members see the host's status as unknown for up to 2 minutes
