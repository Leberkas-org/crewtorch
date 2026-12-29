# Proposal

## Why

Crewtorch is meant for many co-op games, but so far only knows Dirt Town, where a world is one file. Schedule I keeps a save as a folder with hundreds of small files, like many other games. Supporting it proves that the core is general before the desktop app is built on it.

## What Changes

- The client can share saves that are folders.
- Schedule I is supported as the second game.
- Every player keeps their own character, whoever hosts.

## Capabilities

### New Capabilities

- `folder-saves`: detecting, uploading and placing saves that consist of a folder.
- `schedule-1`: finding Schedule I saves, telling them apart and changing the host.

### Modified Capabilities

None. Dirt Town behaves as before.

## Impact

- `src/Crewtorch.Games` and `src/Crewtorch.Client`. The server and the protocol stay the same.
- Needs a current Schedule I save. The ones at hand are from game version 0.3.5 of May 2025.
