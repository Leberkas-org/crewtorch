# Proposal

## Why

The product depends on four things nobody has proven yet. Finding out now costs little; finding out after the server and app exist could cost the whole project.

## What Changes

- Test whether a Dirt Town save from one Steam account can be loaded and hosted by another account, in a different save slot.
- Test what Steam Cloud does when a save is moved out of the game's `saves` folder.
- Test whether Avalonia, Akka.Hosting, Akka.Streams, a WebSocket client and Velopack work together in one Native AOT app that updates itself.
- Test Steam sign-in from a desktop app through a server behind Traefik.
- Write the results down and correct the overall design and the later changes where they turn out wrong.

All code from this change is throwaway and lives in `spikes/`.

## Capabilities

### New Capabilities

None. This change produces knowledge, not product behaviour, so it sets `skip_specs: true`.

### Modified Capabilities

None.

## Impact

- New folder `spikes/`, which no product project may reference.
- New document `docs/spikes/results.md`.
- Needs a second person who owns Dirt Town, and a test subdomain on the owner's VPS.
- Can change `add-sync-server`, `add-dirt-town-client` and `add-desktop-app`. If the second-account test fails, the project stops for a rethink.
