# Spec Delta

## Purpose

Decides who can see and change which worlds, so that several circles of friends can share one server without seeing each other.

## ADDED Requirements

### Requirement: Groups are separate
The system SHALL show a group's members, worlds and saves only to its members.

#### Scenario: Stranger asks for a group
- **WHEN** a signed-in player who is not a member requests a group
- **THEN** the answer is the same as for a group that does not exist

### Requirement: Creating groups
The system SHALL let only server admins create groups unless the server owner allows every signed-in player.

#### Scenario: Default setting
- **WHEN** a player who is not a server admin tries to create a group with the default setting
- **THEN** the request is refused

### Requirement: Admins and members
The system SHALL give every group at least one admin at all times.

#### Scenario: Last admin leaves
- **WHEN** the only admin tries to leave or give up the role
- **THEN** the request is refused until another member is an admin

### Requirement: Adding by Steam ID
The system SHALL let admins add a member by SteamID64.

#### Scenario: Player has never signed in
- **WHEN** an admin adds a SteamID64 the server does not know yet
- **THEN** that player is a member as soon as they sign in

### Requirement: Invite links
The system SHALL let admins create invite links that work once and expire after 7 days.

#### Scenario: Link used
- **WHEN** a signed-in player opens a valid invite link
- **THEN** the player becomes a member and the link stops working

#### Scenario: Link expired
- **WHEN** a player opens a link older than 7 days
- **THEN** the player does not become a member and is told that it expired

### Requirement: Removing members
The system SHALL end a removed member's access to the group at once.

#### Scenario: Removed member is hosting
- **WHEN** an admin confirms the removal of a member who is hosting
- **THEN** the session ends, the last uploaded version stays the head, and further uploads from that member are refused
