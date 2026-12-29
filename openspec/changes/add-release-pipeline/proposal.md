# Proposal

## Why

The product is meant for everyone who wants to run it. That needs downloads people can trust and a server that can be set up without help.

## What Changes

- Add automatic builds and tests for every change.
- Add releases with a server image, an installer and an update feed.
- Add an example setup with Docker Compose, Traefik and MongoDB.
- Add instructions for installing, updating, backing up and restoring.

## Capabilities

### New Capabilities

- `release-delivery`: how tested versions reach players and server owners.
- `server-hosting`: how a server owner installs, updates, backs up and restores a server.

### Modified Capabilities

None.

## Impact

- New workflows in `.github/`, an example setup in `deploy/` and guides in `docs/`.
- Needs a GitHub repository, which the owner creates and pushes to.
