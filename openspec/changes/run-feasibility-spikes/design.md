# Design

## Context

See proposal.md for the reasons. The owner's PC holds real worlds in `%APPDATA%\Dirt Town\<account id>\saves`, and Steam Cloud syncs that folder.

## Goals / Non-Goals

**Goals:**
- A clear yes or no for each question, with the evidence written down.
- No risk to real saves.

**Non-Goals:**
- Code that is kept, tests, or a nice interface.
- Linux and Steam Deck.

## Decisions

- **Order:** the second-account test comes first, because only it can end the project. It needs no code.
- **Backups first:** the whole `Dirt Town` folder is copied to a dated folder outside `%APPDATA%` before any test. Tests use a copied save in a free slot, never `valley.save` or `flower_hill.save`.
- **One AOT app for everything:** testing the libraries one by one would miss conflicts between them. The app opens a window, runs a small stream through an actor, exchanges a WebSocket message, and updates itself from a local folder feed.
- **AOT fallback:** if the combined app fails and there is no small fix, the product ships self-contained without AOT. The architecture stays the same.
- **Sign-in as in the product:** browser, Steam OpenID, one-time code to a local port, exchange for a token. A shortcut would not test the risky part.

## Risks / Trade-offs

- [Steam Cloud syncs a test save to other PCs] → Test saves are removed at the end, and the owner checks the Steam Cloud state.
- [The test server is reachable from the internet] → It stores nothing, runs only during the test, and is removed afterwards.
- [A single successful load proves little] → The friend also plays, saves, and sends the save back, and the owner loads it again.
