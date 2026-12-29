# Spec Delta

## Purpose

Gives players a simple window and tray icon to share, host and restore worlds, with clear questions whenever a decision is theirs.

## ADDED Requirements

### Requirement: Connecting to a server
The system SHALL let a player add a server by its address or an invite link and sign in through Steam.

#### Scenario: Invite link
- **WHEN** a new player opens the app and pastes an invite link
- **THEN** the player signs in through Steam and then sees the group

### Requirement: World overview
The system SHALL show each world with its game, last player, last save time and current host.

#### Scenario: Somebody is playing
- **WHEN** a friend is hosting with three players
- **THEN** the world shows the friend's name, the player count and the last save time

#### Scenario: Several games
- **WHEN** the crew shares worlds of more than one game
- **THEN** the worlds are listed under the name of their game

#### Scenario: Game is not known yet
- **WHEN** a friend shares a world of a game this app version does not support
- **THEN** the world is shown and the player is told to update the app

### Requirement: One main action
The system SHALL offer for each world the one action that makes sense now, such as Host, Hand back or Take over, and say why when none is possible.

#### Scenario: World is busy
- **WHEN** somebody else is hosting and playing
- **THEN** Host is not available, the reason is visible, and the player can start the game to join

### Requirement: Starting the game
The system SHALL offer to start the game through Steam when a world is ready to play or a friend is hosting, and MUST NOT start it without a click.

#### Scenario: World is ready
- **WHEN** the shared world was placed and the player clicks the start button
- **THEN** Steam starts the game and the app says which entry to load

#### Scenario: Not installed
- **WHEN** the game is not installed
- **THEN** the app offers to open its page in Steam instead

### Requirement: Game icons
The system SHALL show the icon of each game from the player's own Steam files, and the first letter of its name when there is none.

#### Scenario: Steam has no icon
- **WHEN** Steam's files contain no icon for the game
- **THEN** the first letter of its name is shown

### Requirement: Question after the game closes
The system SHALL ask whether to hand the world back when the game closes, and MUST NOT hand it back without an answer.

#### Scenario: Player ignores the question
- **WHEN** the player does not answer
- **THEN** the session stays open and the world shows that it is waiting to be handed back

### Requirement: Confirming a takeover
The system SHALL name the host, the last contact and the last uploaded save before a takeover, and warn that later progress may exist.

#### Scenario: Player cancels
- **WHEN** the player cancels the confirmation
- **THEN** nothing changes

### Requirement: Resolving a mismatch
The system SHALL show both versions with author, time and size, and explain what push and pull do before the player chooses.

#### Scenario: Question is closed
- **WHEN** the player closes the question without choosing
- **THEN** the world keeps showing that a choice is open

### Requirement: History
The system SHALL let players see, restore and pin versions, and let admins delete them.

#### Scenario: Restore
- **WHEN** a player restores a version
- **THEN** the app says that the current version stays in the history and asks for confirmation

### Requirement: Tray icon
The system SHALL keep running in the tray when the window is closed, and warn before quitting while a world is hosted or a transfer is running.

#### Scenario: Quit while hosting
- **WHEN** the player quits the app while hosting
- **THEN** the app warns that new saves will not be uploaded until it runs again

### Requirement: Notifications
The system SHALL notify the player when a transfer fails, a session is taken over or a decision is needed, and let the player turn other notifications off.

#### Scenario: Taken over
- **WHEN** somebody takes over the player's session
- **THEN** the player gets a notification that names who did it

### Requirement: Languages and access
The system SHALL offer English and German and be fully usable with the keyboard.

#### Scenario: German Windows
- **WHEN** the app starts for the first time on a German system
- **THEN** it is shown in German
