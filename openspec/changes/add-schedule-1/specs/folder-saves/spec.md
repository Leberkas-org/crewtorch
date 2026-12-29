# Spec Delta

## Purpose

Lets a game keep a world in a folder with many files, with the same safety as a single file.

## ADDED Requirements

### Requirement: Whole folders
The system SHALL treat all files of a save folder as one version.

#### Scenario: One file changes
- **WHEN** the game changes one of hundreds of files
- **THEN** a new version with the complete folder is uploaded

#### Scenario: Nothing changes
- **WHEN** the game writes the same content again
- **THEN** nothing is uploaded

### Requirement: Finished folders only
The system SHALL upload a folder only when no file in it has changed for a while and all files are complete.

#### Scenario: Game crashes while saving
- **WHEN** the game crashes after writing half of the files and leaves one cut off
- **THEN** nothing is uploaded and the player can go on with the last good version

### Requirement: Folders appear completely
The system SHALL place a folder completely or not at all, and MUST NOT change a folder it did not place.

#### Scenario: Power cut while placing
- **WHEN** the PC loses power while a folder is being placed
- **THEN** the game never sees a part of it, and the app finishes the step after its next start

### Requirement: Harmful packages
The system SHALL refuse a package with names that leave the save folder, or with more or larger files than the game allows.

#### Scenario: Name outside the folder
- **WHEN** a package contains the name `../../startup.bat`
- **THEN** nothing is written and the player sees an error
