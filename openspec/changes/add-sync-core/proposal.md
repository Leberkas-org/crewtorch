# Proposal

## Why

The rules that decide whose save counts are the heart of the product, and a mistake in them loses somebody's progress. They come first, on their own, so they can be tested hard before any network or file code exists.

## What Changes

- Set up the .NET 10 solution, central package versions and test projects.
- Add the rules for hosting sessions, takeover and handing back.
- Add the rules for versions, history, restore, pinning and retention.
- Add the rules for detecting a mismatch and for push or pull.
- Add the messages the app and the server will exchange.
- Add a simulation that runs random actions, crashes and disconnects, and checks that no finished save gets lost.

## Capabilities

### New Capabilities

- `world-hosting`: who may host a world, take it over, or hand it back.
- `world-history`: which versions of a world exist, how long they are kept, and how to return to one.
- `save-mismatch`: what happens when a player has progress the shared world does not have.

### Modified Capabilities

None.

## Impact

- New projects `Crewtorch.Core` and `Crewtorch.Protocol` with tests.
- The server and the client both build on these rules, so later changes must not repeat them.
