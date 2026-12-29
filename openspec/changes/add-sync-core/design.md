# Design

## Context

There is no product code yet. The server and the app need the same rules, so the rules live in a library without I/O.

## Goals / Non-Goals

**Goals:**
- Every rule can be tested without a network, a disk or a clock.
- One place decides; the server and the client only carry out the result.

**Non-Goals:**
- Database, actors, file handling, user interface.
- Event sourcing. Events describe what changed; the database stores the resulting documents.

## Decisions

- **Decide and apply.** `WorldRules.Decide(WorldState state, WorldCommand command, DateTimeOffset now)` returns either a list of `WorldEvent` or a `Refusal`. `WorldRules.Apply(WorldState state, WorldEvent change)` returns the new state. Both are pure. Calling methods on a mutable world object was the alternative, but it makes the simulation and retries harder.
- **Host activity is an input.** Commands that depend on it carry `HostActivity` (`Offline`, `Preparing`, `Playing`, `Uploading`, `Idle`, `Unknown`). The rules never look at connections.
- **Commands:** `TakeHosting`, `TakeOver`, `EndSession`, `HandBack`, `CommitRun`, `CommitSideCopy`, `PushSideCopy`, `Restore`, `SetPinned`, `DeleteVersion`. Each has a client-generated `RequestId`.
- **Refusals are values**, not exceptions, with a stable code such as `AlreadyHosted`, `HostBusy`, `NotHosting`, `HeadMoved`, `NotAdmin`, `IsHead`. The app turns codes into text.
- **Version kinds:** `Run`, `Restored`, `SideCopy`. A restored version counts as a run for retention. Pushing a side copy turns it into the head and marks the previous head as a side copy.
- **Retention is separate:** `RetentionRules.Expired(WorldState state, RetentionSettings settings, DateTimeOffset now)` returns version IDs. It runs after changes and never inside them.
- **Client rules:** `MismatchRules.Check(LocalCopy local, WorldState server)` returns `NothingToSend`, `CanUpload` or `Mismatch`.
- **Strong IDs:** `readonly record struct` types for world, version, session, run, request, group and Steam ID, so they cannot be mixed up.
- **Protocol:** plain records with a source-generated `JsonSerializerContext`. Unknown fields are ignored, so either side can be newer.
- **Tests:** xUnit. The simulation uses a seeded random generator and prints the seed when it fails. A property-testing library would shrink failures better, but a seeded loop is easier to follow and enough here.

## Risks / Trade-offs

- [The simulation repeats the mistakes of the rules] → It checks only the outcome, "every finished save still exists somewhere", and does not reuse rule code for that check.
- [Request IDs grow without limit] → The state keeps the IDs of the current session and of the last 50 requests.
