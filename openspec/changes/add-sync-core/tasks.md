# Tasks

## 1. Solution

- [ ] 1.1 Create the solution, `Directory.Build.props` (nullable, warnings as errors, AOT analyzers for non-server projects), `Directory.Packages.props`, `global.json` and `.editorconfig`; verify `dotnet build` succeeds
- [ ] 1.2 Create `src/Crewtorch.Core`, `src/Crewtorch.Protocol` and their xUnit projects in `tests/`; verify `dotnet test` runs

## 2. Hosting rules

- [ ] 2.1 Add the ID types, `WorldState`, `WorldCommand`, `WorldEvent` and `Refusal`; verify tests for equality and for rejecting empty IDs pass
- [ ] 2.2 Test-first: `TakeHosting`, `CommitRun` and `HandBack` with every scenario in `world-hosting`; verify the tests pass
- [ ] 2.3 Test-first: `TakeOver` for each `HostActivity` and `EndSession` by admin and non-admin; verify the tests pass
- [ ] 2.4 Test-first: a repeated `RequestId` gives the same answer without new events; verify with `dotnet test tests/Crewtorch.Core.Tests`

## 3. History rules

- [ ] 3.1 Test-first: a new upload in the same run replaces the previous one, and a new run adds one; verify the tests pass
- [ ] 3.2 Test-first: `Restore`, `SetPinned` and `DeleteVersion`, including every refusal; verify the tests pass
- [ ] 3.3 Test-first: `RetentionRules.Expired` with 10 runs, 30 days, pinned versions and the head; verify with `dotnet test tests/Crewtorch.Core.Tests`

## 4. Mismatch rules

- [ ] 4.1 Test-first: `MismatchRules.Check` for the three detection scenarios; verify the tests pass
- [ ] 4.2 Test-first: `CommitSideCopy` and `PushSideCopy`, including a hosted world and a moved head; verify with `dotnet test tests/Crewtorch.Core.Tests`

## 5. Protocol

- [ ] 5.1 Test-first: request, response and live message records survive a JSON round trip and ignore unknown fields; verify with `dotnet test tests/Crewtorch.Protocol.Tests`

## 6. Simulation

- [ ] 6.1 Build a simulation with three players that play, save, lose connection, crash, take over, push, pull and restore at random; verify the same seed gives the same run
- [ ] 6.2 Check after every step that each finished save is on a player's PC, in the history, or removed by a retention rule, and that at most one session exists; verify 10,000 seeds pass
- [ ] 6.3 Break one rule on purpose and confirm the simulation finds it, then undo the change; verify `dotnet test` passes for the whole solution
