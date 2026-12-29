# Proposal

## Why

Players need one place that is always reachable, holds the newest save and knows who is hosting. A group should be able to run it on its own server.

## What Changes

- Add a self-hosted server with an HTTPS API and a live connection.
- Add sign-in through Steam and device tokens.
- Add groups with admins, members and invites. One server holds many groups.
- Add shared worlds, with the hosting, history and mismatch rules from `add-sync-core` stored in MongoDB.
- Add save storage in 4 MB chunks, with resumable uploads, cleanup and limits.
- Add settings, a health check and a command that checks stored data.

## Capabilities

### New Capabilities

- `steam-sign-in`: proving who a player is and keeping their devices signed in.
- `groups`: who belongs together, who is an admin, and how people join.
- `shared-worlds`: adding, listing, renaming and deleting worlds in a group.
- `save-storage`: storing and returning save files completely and correctly.
- `live-status`: showing who is hosting and what is going on.
- `server-operation`: what a server owner configures, checks and backs up.

### Modified Capabilities

None. The rules from `add-sync-core` are used as they are.

## Impact

- New project `Crewtorch.Server` with tests. New dependencies: ASP.NET Core, Akka.Hosting, MongoDB.Driver, Testcontainers.
- Needs `add-sync-core` finished and the Steam sign-in result from `run-feasibility-spikes`.
- Stores SteamID64s and display names, which are personal data.
