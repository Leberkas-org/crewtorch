# Tasks

## 1. Finding pictures

- [ ] 1.1 Test-first with the fake Steam: read the address of the picture for a SteamID64, refuse other hosts, redirects, large files and content that is no image, and treat Steam's standard picture as none; verify the tests pass
- [ ] 1.2 Test-first: background service that looks after sign-in and once a day, keeps an earlier picture when Steam fails, and ends the round when Steam refuses; verify with the fake clock
- [ ] 1.3 Test-first: signing in does not wait for a slow answer about the picture; verify the test passes
- [ ] 1.4 Remove pictures of players who are in no crew; verify in the housekeeping test
- [ ] 1.5 Verify the group with `dotnet test tests/Crewtorch.Server.Tests`

## 2. Passing them on

- [ ] 2.1 Test-first: optional field on a player that an older app and an older server can do without; verify with `dotnet test tests/Crewtorch.Protocol.Tests`
- [ ] 2.2 Test-first: route for a picture, only for signed-in players, and the live message after a change; verify with `dotnet test tests/Crewtorch.Server.Tests`

## 3. Showing them

- [ ] 3.1 Test-first: the client loads a picture once, checks its hash, keeps it for the next start without a connection and removes unused ones; verify with `dotnet test tests/Crewtorch.Client.Tests`
- [ ] 3.2 Test-first: one control for a face with picture, letter and the mark of the host, and the letter for a missing or damaged picture; verify the tests pass
- [ ] 3.3 Use it on the crew page and on the saves; verify screenshots with and without pictures in both looks
- [ ] 3.4 Verify the group with `dotnet test tests/Crewtorch.Desktop.Tests`

## 4. Real use

- [ ] 4.1 Verify the server container finds the picture of a public Steam profile without a key
- [ ] 4.2 Verify `dotnet publish src/Crewtorch.Desktop -r win-x64` gives no new trimming or AOT warnings and the app starts
- [ ] 4.3 Owner updates the server and sees the pictures of the crew
