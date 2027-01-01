# crew-page Specification

## Purpose

Shows players who is in their crews and who is hosting, and lets them invite friends and manage a crew without getting in the way of everyday use.

## Requirements

### Requirement: One crew at a time
The system SHALL show one crew per page under its name, and list the crews in the side menu when the player is in more than one.

#### Scenario: Several crews
- **WHEN** a player is in two crews and chooses the second one in the side menu
- **THEN** the page shows the second crew and its entry is marked

#### Scenario: Only one crew
- **WHEN** a player is in one crew and opens the crew page
- **THEN** that crew is shown and the side menu has no entries below "Crew"

#### Scenario: Shown crew is gone
- **WHEN** the player leaves or is removed from the crew that is shown
- **THEN** another crew is shown, or the page for players without a crew

#### Scenario: New crew
- **WHEN** the player joins or creates a crew on the crew page
- **THEN** the page shows that crew

### Requirement: Members and what they play
The system SHALL show each member with a face, the name, whether they are an admin, and the save they are hosting or last played when that is known.

#### Scenario: Somebody is hosting
- **WHEN** a member is hosting a save of the crew
- **THEN** the member is at the top, holds the torch, and the name of the save is shown

#### Scenario: Host is offline
- **WHEN** the host is offline
- **THEN** the torch is faded and the page says that the host is offline

#### Scenario: Not hosting
- **WHEN** a member is not hosting and was the last one to play a save of the crew
- **THEN** the page shows the name of that save and when it was played

#### Scenario: No connection
- **WHEN** the app has no connection to the server
- **THEN** the known members are shown and nobody is shown as hosting

#### Scenario: Member without a name
- **WHEN** a member was added by SteamID64 and has not chosen a name
- **THEN** the page shows the SteamID64 and says that there is no name yet

### Requirement: Colors of faces
The system SHALL give every member of a crew a color of their own, which is the same for everybody in the crew and on every page.

#### Scenario: Two members with the same first letter
- **WHEN** two members of a crew have names with the same first letter
- **THEN** their faces have different colors

#### Scenario: Large crew
- **WHEN** a crew has more members than there are colors
- **THEN** colors are used again and the letters stay readable

### Requirement: Inviting a friend
The system SHALL offer admins one action to invite a friend, which shows a new invite link to copy.

#### Scenario: Link
- **WHEN** an admin chooses to invite a friend and copies the link
- **THEN** the link is in the clipboard, the button says that it was copied, and the dialog says that the link works once and for 7 days

#### Scenario: Normal member
- **WHEN** a member who is not an admin opens the crew page
- **THEN** there is no action to invite a friend

### Requirement: Managing members
The system SHALL let admins change the role of other members and remove them, and ask before removing anybody.

#### Scenario: Remove
- **WHEN** an admin chooses to remove a member and cancels the question
- **THEN** the member stays in the crew

#### Scenario: Normal member
- **WHEN** a member who is not an admin opens the crew page
- **THEN** changing roles and removing are not offered for other members

### Requirement: Adding a member to another crew
The system SHALL offer for each other member to add them to those of the player's crews where the player is an admin and the member is missing.

#### Scenario: Second crew
- **WHEN** a player who is an admin of a second crew adds a member of the first one to it
- **THEN** the member is in the second crew without an invite link and the app says so

#### Scenario: Nothing to offer
- **WHEN** the member is already in the other crews, or the player is not an admin there
- **THEN** the action is not offered

### Requirement: Renaming a crew
The system SHALL let admins rename the crew.

#### Scenario: New name
- **WHEN** an admin gives the crew a new name
- **THEN** every member with a connection sees the new name without restarting the app

### Requirement: Leaving a crew
The system SHALL let a member leave after a confirmation, and say why when the only admin cannot leave.

#### Scenario: Only admin
- **WHEN** the only admin opens the menu of the crew
- **THEN** leaving is not available and the menu says that somebody else must become an admin first

### Requirement: Storage of a crew
The system SHALL show how much of its storage a crew uses as a bar and in numbers, and warn when 90 percent or more is used.

#### Scenario: Almost full
- **WHEN** a crew uses 90 percent or more of its storage
- **THEN** the bar changes its color and a text says that an admin can delete old versions

#### Scenario: Current number
- **WHEN** a save was uploaded since the app connected and the player opens the crew page with a connection
- **THEN** the bar includes that upload

### Requirement: Joining and creating crews
The system SHALL let players join a crew by invite link, and offer to create one only to players the server allows to.

#### Scenario: No crew and not allowed to create one
- **WHEN** a player without a crew may not create one on this server
- **THEN** the page asks for an invite link and does not mention creating a crew

#### Scenario: Invite link does not work
- **WHEN** a player enters an invite link that was already used
- **THEN** the input stays and the reason is shown next to it
