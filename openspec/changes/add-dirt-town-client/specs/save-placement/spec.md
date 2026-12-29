# Spec Delta

## Purpose

Puts a shared world where the game can load it and removes it afterwards, without ever harming a player's own saves.

## ADDED Requirements

### Requirement: Foreign files are untouchable
The system MUST NOT overwrite, move or delete a file in a game folder that it did not place there.

#### Scenario: Player has a private world
- **WHEN** a shared Valley world is placed and the player already has a private Valley save
- **THEN** the shared world gets a free slot and the private save is unchanged

#### Scenario: Another Steam account on the same PC
- **WHEN** another Steam account signs in to the app under the same Windows user
- **THEN** that player's saves are not touched, and the first player's work continues when they sign in again

### Requirement: Placement only while hosting
The system SHALL keep a shared world in the game folder only while the player holds its session, or while a decision about it is open.

#### Scenario: Handing back
- **WHEN** the server has confirmed the last version and the session has ended
- **THEN** the files are moved from the game folder to the app's library folder

#### Scenario: Last version is not confirmed
- **WHEN** the player hands back but the server cannot be reached
- **THEN** the files stay in the game folder and the session stays open

### Requirement: Game must be closed
The system SHALL place, move or replace files in a game folder only while the game is closed.

#### Scenario: Game is running
- **WHEN** the player clicks Host while the game is running
- **THEN** nothing is placed and the player is asked to close the game

### Requirement: Complete files only
The system SHALL check every downloaded file against its hash before it appears in the game folder.

#### Scenario: Disk is full
- **WHEN** the disk runs full during a download
- **THEN** nothing appears in the game folder and the player is told why

### Requirement: Recovery
The system SHALL finish or undo an interrupted file step at the next start.

#### Scenario: Power cut while moving files
- **WHEN** the PC loses power while a world is being placed or moved out
- **THEN** after the next start the complete save exists in the game folder or the library folder

#### Scenario: Played before placing was finished
- **WHEN** the app stops after the file became visible and the player plays before the app has continued
- **THEN** that progress is uploaded like any other save

#### Scenario: Placing keeps failing
- **WHEN** the world cannot be placed and the player hands back
- **THEN** the session ends

### Requirement: Taken over
The system SHALL move an unchanged copy out of the game folder after the session was taken over and the game is closed.

#### Scenario: Old host returns without new progress
- **WHEN** the old host's app learns of the takeover and has nothing unsent
- **THEN** the copy is moved to the library folder and the player is told who took over

### Requirement: Library copies
The system SHALL keep the last handed-back copy of each world for 30 days and offer it when the server no longer knows that version.

#### Scenario: Server was restored from a backup
- **WHEN** the server's history does not contain the player's last handed-back version
- **THEN** the app offers to upload it as a side copy

#### Scenario: Not known yet
- **WHEN** the player wants to host before the app has seen the history
- **THEN** hosting begins only after the last version is known to be on the server

#### Scenario: Backup from during a session
- **WHEN** the restored server has the player's session but not their last save
- **THEN** the save is uploaded as a side copy, the session ends and the player chooses between push and pull

### Requirement: Safe paths
The system SHALL refuse file names from the server that leave the target folder, do not fit the game definition, or lead through a link.

#### Scenario: Harmful name
- **WHEN** a version contains the file name `..\..\startup.bat`
- **THEN** nothing is written and the player sees an error
