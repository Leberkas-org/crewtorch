# appearance Specification

## Purpose

Lets players use the desktop app in a light or a dark look that fits their Windows and stays readable everywhere.

## Requirements

### Requirement: Light and dark look
The system SHALL offer a light and a dark look and follow the setting of Windows until the player chooses one.

#### Scenario: Nothing chosen
- **WHEN** the player has not chosen a look and Windows is set to dark apps
- **THEN** the app is dark

#### Scenario: Chosen look
- **WHEN** the player chooses the dark look in the settings
- **THEN** the app changes at once and is still dark after a restart

### Requirement: Readable selection
The system SHALL keep selected text readable in both looks.

#### Scenario: Selected invite link
- **WHEN** the text of an input is selected
- **THEN** the text stands out clearly from the color of the selection
