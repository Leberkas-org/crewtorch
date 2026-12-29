# Spec Delta

## Purpose

Makes sure that everything players and server owners download was built and tested from the public source.

## ADDED Requirements

### Requirement: Tested before release
The system SHALL publish a release only when all tests pass for exactly that source version.

#### Scenario: A test fails
- **WHEN** a version tag is pushed and a test fails
- **THEN** neither the image nor the installer is published

### Requirement: Matching versions
The system SHALL publish the server image, the installer and the update feed of a release with the same version number.

#### Scenario: Release 0.2.0
- **WHEN** version 0.2.0 is released
- **THEN** the image, the installer and the update feed all say 0.2.0

### Requirement: Server image
The system SHALL publish the server image for amd64 and arm64.

#### Scenario: ARM server
- **WHEN** an owner starts the image on an arm64 host
- **THEN** the server becomes healthy

### Requirement: Licence information
The system SHALL ship the AGPL-3.0 text, the notices of used components and a link to the source with every release.

#### Scenario: Player looks for the source
- **WHEN** a player opens the app's About page
- **THEN** it links to the source of exactly this version
