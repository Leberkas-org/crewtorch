# Spec Delta

## Purpose

Describes each supported game in one place, so new games can be added without touching the sync logic.

## ADDED Requirements

### Requirement: Finding saves
The system SHALL list the saves of a supported game for the signed-in Steam account.

#### Scenario: Several Steam accounts on one PC
- **WHEN** the PC has save folders for two Steam accounts
- **THEN** only the folder of the signed-in account is used

#### Scenario: Game is not installed
- **WHEN** the game's save folder does not exist
- **THEN** the game is shown as not found and nothing is created

### Requirement: Dirt Town
The system SHALL support Dirt Town worlds, where each world is one `.save` file.

#### Scenario: Free slot
- **WHEN** `valley.save` and `valley.3.save` exist and a Valley world is placed
- **THEN** it is placed as `valley.2.save`

#### Scenario: Not a Dirt Town save
- **WHEN** a file with the ending `.save` does not start with the game's file signature
- **THEN** it is not offered or uploaded

### Requirement: Telling the player what to load
The system SHALL say which entry the player has to load in the game.

#### Scenario: Two Valley worlds in the list
- **WHEN** a shared Valley world is placed next to a private one
- **THEN** the app names the site and the details that tell the two entries apart

### Requirement: Game version warning
The system SHALL warn before placing a world that was saved by a newer version of the game than the installed one.

#### Scenario: Game is outdated
- **WHEN** the installed build is older than the build of the head
- **THEN** the player is warned before anything is placed

### Requirement: Live details
The system SHALL report hosting, player count and last save time for Dirt Town when its log contains them.

#### Scenario: Player joins
- **WHEN** the log shows that a player joined the host
- **THEN** the reported player count goes up by one
