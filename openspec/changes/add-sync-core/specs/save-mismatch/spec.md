# Spec Delta

## Purpose

Protects progress that did not reach the shared world in time, and leaves the choice between two versions to a person.

## ADDED Requirements

### Requirement: Detecting a mismatch
The system SHALL report a mismatch when a player's copy has changes the server does not have and the player no longer holds the session.

#### Scenario: Head has moved
- **WHEN** a former host returns with unsent progress and the new host has already uploaded
- **THEN** a mismatch is reported

#### Scenario: Head has not moved
- **WHEN** a former host returns with unsent progress and the new host has not uploaded yet
- **THEN** a mismatch is reported

#### Scenario: Nothing unsent
- **WHEN** a former host returns and all progress was uploaded before the takeover
- **THEN** no mismatch is reported

### Requirement: Progress is secured first
The system SHALL store the unsent progress as a side copy before it asks the player to choose.

#### Scenario: Player never chooses
- **WHEN** a mismatch is reported and the player ignores the question
- **THEN** the progress is in the history as a side copy and the head is unchanged

### Requirement: Push
The system SHALL make the player's version the head when the player chooses push and nobody is hosting.

#### Scenario: Push to a free world
- **WHEN** the player pushes and nobody is hosting
- **THEN** the player's version becomes the head and the previous head is kept as a side copy

#### Scenario: Somebody is hosting
- **WHEN** the player wants to push while somebody else is hosting
- **THEN** the push is refused, the choice stays open, and the current host is told that newer progress exists

#### Scenario: Head changed while choosing
- **WHEN** the head changes between showing the choice and pushing
- **THEN** the push is refused and the choice is shown again with the new head

### Requirement: Pull
The system SHALL leave the head unchanged when the player chooses pull.

#### Scenario: Player pulls
- **WHEN** the player chooses pull
- **THEN** the head stays as it is and the player's version stays in the history as a side copy

### Requirement: No automatic choice
The system MUST NOT choose between two versions or combine them.

#### Scenario: One version is much newer
- **WHEN** one of the two versions has more playtime than the other
- **THEN** the system shows this and still waits for the player's choice
