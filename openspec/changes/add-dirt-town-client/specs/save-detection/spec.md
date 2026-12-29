# Spec Delta

## Purpose

Recognises finished saves of the shared world while the game is running, without disturbing the game.

## ADDED Requirements

### Requirement: Finished saves only
The system SHALL treat a save as finished only when it has stopped changing and passes the game's validity check.

#### Scenario: Slow save
- **WHEN** the game takes several seconds to write a save
- **THEN** nothing is uploaded until the file is complete

#### Scenario: File changes while being copied
- **WHEN** the game writes to the file while the app copies it
- **THEN** the copy is thrown away and tried again

#### Scenario: Game crashes while saving
- **WHEN** the game crashes and leaves a save that ends too early
- **THEN** it is not uploaded and the player is asked what to do

#### Scenario: Handing back right after saving
- **WHEN** the player asks to hand back right after the game has saved
- **THEN** that save is uploaded before the world is handed back

### Requirement: The game is not disturbed
The system MUST NOT stop the game from writing, replacing or deleting its saves.

#### Scenario: Save during a copy
- **WHEN** the game saves while the app is reading the file
- **THEN** the game's save succeeds

### Requirement: Wrong world
The system SHALL stop uploading and ask the player when the file no longer looks like the shared world.

#### Scenario: New world in the same slot
- **WHEN** the player deletes the shared world in the game and a new world takes its file name
- **THEN** nothing is uploaded and the player is asked what to do

#### Scenario: Older progress
- **WHEN** the file's progress is behind the last known version
- **THEN** nothing is uploaded and the player is asked what to do

#### Scenario: Player confirms a doubtful save
- **WHEN** the player says that a doubtful save is the shared world
- **THEN** it is uploaded and the version before it stays in the history

#### Scenario: Game update changes the format
- **WHEN** a save of an unknown format no longer ends like the ones before
- **THEN** nothing is uploaded and the player is asked what to do

### Requirement: Game log is optional
The system SHALL detect saves correctly without any information from the game's log.

#### Scenario: Log wording changes
- **WHEN** a game update changes the text of the log
- **THEN** saves are still detected and only the live details are missing

### Requirement: Runs
The system SHALL count each start-to-close of the game during a session as one run.

#### Scenario: App restarts while the game runs
- **WHEN** the app is restarted while the game keeps running
- **THEN** further saves belong to the same run
