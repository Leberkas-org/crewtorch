# Proposal

## Why

The rules and the server are worth nothing until real saves move safely between a game folder and the server. This is where a mistake destroys someone's world, so it is built and tested before any window exists.

## What Changes

- Add placing shared worlds in the game folder and moving them out again.
- Add detecting finished saves while the game runs.
- Add resumable transfers that also cope with being offline.
- Add recovery after a crash at any step.
- Add game definitions, with Dirt Town as the first one.
- Add a command-line client for testing. It is not shipped to players.

## Capabilities

### New Capabilities

- `save-placement`: putting shared saves into a game folder and taking them out without harming other files.
- `save-detection`: noticing when a game has finished a save and whether it belongs to the shared world.
- `save-transfer`: getting saves to and from the server despite bad connections and crashes.
- `game-support`: describing a game so the rest of the product can work with it.

### Modified Capabilities

None.

## Impact

- New projects `Crewtorch.Games`, `Crewtorch.Client` and `Crewtorch.Cli` with tests.
- Reads and writes `%APPDATA%\Dirt Town\<account id>\saves` on players' PCs.
- Needs the results for the second Steam account and Steam Cloud from `run-feasibility-spikes`.
