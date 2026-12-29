# Tasks

## 1. Dirt Town support

- [x] 1.1 Create `src/Crewtorch.Games` and its tests; test-first: find the save folder for a SteamID64 and list saves in a temporary folder; verify the tests pass
- [x] 1.2 Test-first: header reader and validity check with small synthetic files, including empty, cut-off and foreign files; verify the tests pass
- [x] 1.3 Test-first: free slot rule and continuity check; verify the scenarios in `game-support` and `save-detection` pass
- [x] 1.4 Test-first: log reader with recorded extracts without personal data, including unknown wording; verify with `dotnet test tests/Crewtorch.Games.Tests`

## 2. Safe file steps

- [x] 2.1 Create `src/Crewtorch.Client` and its tests; test-first: atomic `state.json` with a damaged and a missing file; verify the tests pass
- [x] 2.2 Test-first: place and move out with copy, check and remove; verify private saves are unchanged by hash
- [x] 2.3 Test-first: stop the process after every single step of placing and moving; verify a complete save exists after each recovery
- [x] 2.4 Test-first: harmful names, links and a full disk; verify with `dotnet test tests/Crewtorch.Client.Tests`

## 3. Detecting saves

- [x] 3.1 Build a fake game that saves slowly, writes half a file, replaces files and changes the world in a slot; verify it runs in tests
- [x] 3.2 Test-first: finished saves, changes during copying and missed watcher events; verify the fake game is never blocked
- [x] 3.3 Test-first: runs, including an app restart while the game runs; verify with `dotnet test tests/Crewtorch.Client.Tests`

## 4. Server connection

- [x] 4.1 Test-first: API client with stored token and sign-in through the browser; verify against a server started by the test
- [x] 4.2 Test-first: live connection with reconnect and snapshot; verify presence arrives at a second client
- [x] 4.3 Test-first: upload and download streams with dropped connections; verify stored chunks are not sent twice

## 5. World state machine

- [x] 5.1 Test-first with Akka.TestKit: host, play, upload, hand back; verify every allowed and refused transition
- [x] 5.2 Test-first: offline for an hour, replaced uploads, restart during the last upload; verify the newest save arrives
- [x] 5.3 Test-first: taken over with and without unsent progress, push, pull and an open choice; verify the scenarios in `save-mismatch` pass from the client's side
- [x] 5.4 Test-first: server restored from a backup; verify the library copy is offered
- [ ] 5.5 Apply the Steam Cloud rule from the spike; verify with a test that puts a moved file back

## 6. End to end

- [x] 6.1 Add `src/Crewtorch.Cli` with sign-in, worlds, host, hand back, take over, push, pull and restore; verify `--help` lists them
- [ ] 6.2 Run two command-line clients, the fake game and the server container through 100 random handovers with crashes; verify every finished save is accounted for
- [ ] 6.3 Verify `dotnet publish` of the command-line client with Native AOT gives no new warnings and passes 6.2
- [ ] 6.4 Owner and a friend pass a copy of a real Dirt Town world back and forth twice, after backing up their saves; verify both see the latest progress
