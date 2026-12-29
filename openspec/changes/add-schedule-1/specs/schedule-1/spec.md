# Spec Delta

## Purpose

Lets a crew share a Schedule I save, whoever hosts it.

## ADDED Requirements

### Requirement: Finding saves
The system SHALL list the Schedule I saves of the signed-in Steam account with organisation name, playtime and slot.

#### Scenario: Free slot
- **WHEN** slots 1, 4 and 5 are used and a shared save is placed
- **THEN** it is placed in slot 2

#### Scenario: All slots are used
- **WHEN** the game has no free slot
- **THEN** nothing is placed and the player is asked to free one in the game

### Requirement: Everybody keeps their character
The system SHALL give each player their own character, inventory and progress when the host changes.

#### Scenario: Guest becomes host
- **WHEN** Anna hosted with Ben as guest and Ben hosts next
- **THEN** Ben plays Ben's character, and Anna gets hers when joining

#### Scenario: Player without a character
- **WHEN** a player who never joined this save hosts it
- **THEN** no other player's character is given to them or lost

### Requirement: Another save in the slot
The system SHALL stop uploading and ask the player when the folder belongs to another save or its playtime went back.

#### Scenario: New game in the slot
- **WHEN** the player deletes the shared save in the game and starts a new one in its slot
- **THEN** nothing is uploaded and the player is asked what to do
