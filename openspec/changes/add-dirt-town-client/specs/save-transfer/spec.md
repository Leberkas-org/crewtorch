# Spec Delta

## Purpose

Brings every finished save to the server as soon as possible and never forgets one that could not be sent.

## ADDED Requirements

### Requirement: Upload after each save
The system SHALL upload each finished save of a hosted world, or only the last one of a run if the player chose that.

#### Scenario: Default
- **WHEN** the game finishes a save and the server can be reached
- **THEN** the upload starts without the player doing anything

#### Scenario: Only at the end
- **WHEN** the player chose to upload at the end and the game closes
- **THEN** only the last save of the run is uploaded

### Requirement: Offline play
The system SHALL keep the newest finished save while offline and upload it when the server can be reached again.

#### Scenario: An hour offline
- **WHEN** the game saves twelve times during an hour without a connection
- **THEN** the newest save is uploaded after reconnecting

### Requirement: Newest save wins the queue
The system SHALL replace a waiting upload with a newer save of the same run.

#### Scenario: Slow connection
- **WHEN** a new save is finished while the previous one is still waiting
- **THEN** the older one is skipped and the newer one is uploaded

### Requirement: Restart during a transfer
The system SHALL continue an interrupted transfer after the app or PC restarts.

#### Scenario: PC restarts during the last upload
- **WHEN** the PC restarts while the last save is being uploaded
- **THEN** the app finishes the upload after it starts and the session stays open until then

#### Scenario: Waiting copy is lost
- **WHEN** another program deletes or damages a copy that waits for its upload
- **THEN** it is copied again from the game folder if possible, and later saves are uploaded in any case

#### Scenario: Playing on after an unanswered hand-back
- **WHEN** the player plays on while the hand-back has not reached the server
- **THEN** the new save is uploaded first and the world is handed back afterwards

### Requirement: Progress and errors
The system SHALL show the progress of a transfer and the reason when it cannot continue.

#### Scenario: Sign-in was revoked
- **WHEN** the server refuses the device during an upload
- **THEN** the save is kept locally and the player is asked to sign in

#### Scenario: Access was lost
- **WHEN** a save is waiting and the player no longer has access to the world
- **THEN** the player can stop following the world and the save stays on the PC
