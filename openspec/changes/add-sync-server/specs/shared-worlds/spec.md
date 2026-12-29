# Spec Delta

## Purpose

Lets a group turn a save into a shared world and manage the worlds it has.

## ADDED Requirements

### Requirement: Adding a world
The system SHALL let any member add a world with a name, a game and a first version.

#### Scenario: World added
- **WHEN** a member adds a world and all its data has arrived
- **THEN** every member sees the world and nobody is hosting it

#### Scenario: Upload is interrupted
- **WHEN** the upload of the first version never finishes
- **THEN** no world appears

### Requirement: World names
The system SHALL require world names to be unique within a group, ignoring upper and lower case.

#### Scenario: Name is taken
- **WHEN** a member uses the name of an existing world
- **THEN** the request is refused

### Requirement: World overview
The system SHALL show for each world its name, game, head version, current host and live status.

#### Scenario: Member opens the group
- **WHEN** a member lists the group's worlds
- **THEN** each world shows who last played it, when, and who is hosting it now

### Requirement: Deleting a world
The system SHALL let only admins delete a world, and only while nobody is hosting it.

#### Scenario: Somebody is hosting
- **WHEN** an admin tries to delete a world that is being hosted
- **THEN** the request is refused and names the host
