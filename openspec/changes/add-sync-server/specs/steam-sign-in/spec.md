# Spec Delta

## Purpose

Lets players prove who they are with their Steam account, so a group never has to share passwords or keys.

## ADDED Requirements

### Requirement: Sign in through Steam
The system SHALL identify a player by the SteamID64 that Steam confirms, and MUST verify every sign-in answer with Steam.

#### Scenario: Valid sign-in
- **WHEN** a player finishes signing in on Steam's page
- **THEN** the app that started the sign-in receives a device token for that SteamID64

#### Scenario: Forged answer
- **WHEN** an answer has been changed or was not issued for this server
- **THEN** the sign-in is refused and no token is created

#### Scenario: Answer used twice
- **WHEN** a sign-in answer or one-time code is used a second time
- **THEN** the second use is refused

### Requirement: Only the starting app gets the token
The system SHALL issue a token only to the app that can prove it started the sign-in.

#### Scenario: Code is intercepted
- **WHEN** somebody else presents the one-time code without the starting app's secret
- **THEN** no token is issued

### Requirement: Device tokens
The system SHALL store only a hash of each token and SHALL let players list and revoke their devices.

#### Scenario: Device revoked
- **WHEN** a player revokes a device
- **THEN** the next request from that device is refused and its live connection is closed

### Requirement: Display name
The system SHALL use a name the player enters, or the Steam name when the server owner has configured Steam's Web API.

#### Scenario: First sign-in without a Steam key
- **WHEN** a new player signs in and no Web API key is configured
- **THEN** the player is asked for a display name

### Requirement: Sign-in rate limit
The system SHALL limit sign-in attempts per network address.

#### Scenario: Too many attempts
- **WHEN** one address exceeds the limit
- **THEN** further attempts are refused until the limit resets
