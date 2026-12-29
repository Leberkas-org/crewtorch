# Tasks

## 1. Server skeleton

- [x] 1.1 Create `src/Crewtorch.Server` and `tests/Crewtorch.Server.Tests` with a MongoDB test container; verify a test starts the server and reads `/health`
- [x] 1.2 Test-first: settings validation and `/health` with the database stopped; verify the tests pass
- [x] 1.3 Create the MongoDB indexes at start; verify that starting twice succeeds with `dotnet test tests/Crewtorch.Server.Tests`

## 2. Steam sign-in

- [x] 2.1 Test-first: start, callback and code exchange against a fake Steam endpoint, including forged, reused and expired answers; verify the tests pass
- [x] 2.2 Test-first: device tokens, listing, revoking and display names; verify a revoked token is refused
- [x] 2.3 Add rate limits and log filtering; verify tests for both pass with `dotnet test tests/Crewtorch.Server.Tests`

## 3. Groups

- [x] 3.1 Test-first: create, list, roles, adding by SteamID64 and the last-admin rule; verify the tests pass
- [x] 3.2 Test-first: invites that are used, reused and expired; verify that two simultaneous uses add only one member
- [x] 3.3 Test-first: every group route as a stranger; verify each answers like an unknown group

## 4. Save storage

- [x] 4.1 Test-first: find missing chunks, upload and download, with wrong hashes and oversized bodies; verify the tests pass
- [x] 4.2 Test-first: separation between groups; verify another group's chunk is reported as missing
- [x] 4.3 Test-first: cleanup during an unfinished upload; verify no needed chunk is deleted
- [x] 4.4 Test-first: size and group limits, including a session that is already open; verify with `dotnet test tests/Crewtorch.Server.Tests`

## 5. Worlds and hosting

- [x] 5.1 Add `WorldActor` with loading, saving and idle stop; verify with Akka.TestKit that a failed write leaves the state unchanged
- [x] 5.2 Test-first: add, list, rename and delete worlds; verify the tests pass
- [x] 5.3 Test-first: take, commit, hand back, take over and end session through the API; verify 50 simultaneous attempts to host give exactly one session
- [x] 5.4 Test-first: stop the server between inserting a version and updating the world; verify the repeated commit completes it once
- [x] 5.5 Test-first: restore, pin, delete version, side copy and push through the API; verify the tests pass
- [x] 5.6 Run retention after changes and once a day; verify removed versions free their chunks after cleanup

## 6. Live status

- [x] 6.1 Test-first: snapshot after connecting, changes, and closing on revoked tokens; verify the tests pass
- [x] 6.2 Test-first: ping, 90-second offline rule and the 2 minutes after a start with a controlled clock; verify the tests pass
- [x] 6.3 Test-first: minimum app version blocks hosting but not finishing; verify with `dotnet test tests/Crewtorch.Server.Tests`

## 7. Operation

- [x] 7.1 Add the data check command; verify it finds a chunk removed by the test and returns an error code
- [x] 7.2 Add a Dockerfile with a non-root user and a compose file for local use; verify `docker compose up` reaches a healthy state
- [x] 7.3 Pass a 30 MB random file between two scripted clients through the container; verify the hashes match after ten handovers
