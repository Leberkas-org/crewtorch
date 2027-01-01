# player-pictures Specification

## Purpose

Shows players with their public Steam picture so that friends are easy to recognise, without ever depending on Steam for anything else.

## Requirements

### Requirement: Picture from the SteamID64
The system SHALL find the public Steam picture of a player by SteamID64, without a Steam Web API key.

#### Scenario: Player signs in
- **WHEN** a player with a picture on Steam signs in
- **THEN** the members of the player's crews see the picture without restarting the app

#### Scenario: Server without any Steam setting
- **WHEN** the server has no Steam Web API key
- **THEN** pictures are shown all the same

### Requirement: Changed pictures
The system SHALL look for a changed picture about once a day.

#### Scenario: New picture
- **WHEN** a player has changed the picture on Steam and a day has passed
- **THEN** the crew sees the new one

### Requirement: Letter instead of a picture
The system SHALL show the first letter of the name whenever there is no usable picture, and MUST NOT show an error for it.

#### Scenario: Steam does not answer
- **WHEN** Steam does not answer, answers something unexpected or refuses
- **THEN** a picture found earlier stays, and without one the letter is shown

#### Scenario: No own picture
- **WHEN** a player only has the standard picture of Steam
- **THEN** the letter is shown

#### Scenario: Older server
- **WHEN** the app is connected to a server that does not know pictures
- **THEN** the letters are shown and everything else works

#### Scenario: Damaged picture
- **WHEN** a picture cannot be read by the app
- **THEN** the letter is shown

### Requirement: Nothing waits for a picture
The system MUST NOT delay or refuse signing in, hosting or saving because of a picture.

#### Scenario: Steam is slow
- **WHEN** Steam takes long to answer the request for a picture
- **THEN** signing in is finished without waiting for it

### Requirement: Only the server asks Steam
The system SHALL load pictures in the app from the crew's own server, and only for signed-in players.

#### Scenario: App shows a picture
- **WHEN** the app shows the picture of a friend for the first time
- **THEN** it comes from the crew's server and no request goes to Steam

#### Scenario: Stranger
- **WHEN** somebody who is not signed in requests a picture
- **THEN** the request is refused

### Requirement: Pictures without a connection
The system SHALL keep pictures on the PC, so that they are shown without a connection and not loaded again.

#### Scenario: Started offline
- **WHEN** the app starts without a connection and has shown a picture before
- **THEN** the picture is shown

### Requirement: Only real pictures from Steam
The system SHALL accept pictures only from Steam's own addresses, up to 256 KB, and only when the content is an image.

#### Scenario: Unexpected address
- **WHEN** the answer of Steam names a picture at another address
- **THEN** nothing is loaded from there
