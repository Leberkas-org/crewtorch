# Tasks

## 1. Mockup

- [x] 1.1 Build a clickable HTML mockup with sign-in, overview, world, history, members, settings and all questions, in English and German; verify it opens in a browser
- [ ] 1.2 Owner reviews the mockup; verify the approved version is stored in `docs/mockups/desktop/`

## 2. App shell

- [ ] 2.1 Create `src/Crewtorch.Desktop` and its tests with one instance, window, tray icon and actor bridge; verify a headless test opens the window
- [ ] 2.2 Test-first: warning when quitting during a session or transfer; verify the test passes
- [ ] 2.3 Add English and German texts with a test for missing keys; verify with `dotnet test tests/Crewtorch.Desktop.Tests`

## 3. Sign-in and groups

- [ ] 3.1 Test-first: add a server, sign in, paste an invite link, enter a display name; verify against a server started by the test
- [ ] 3.2 Store the token with DPAPI; verify it is not readable in the file and survives a restart
- [ ] 3.3 Test-first: members, roles, invites and devices; verify member and admin see the right actions

## 4. Worlds

- [ ] 4.1 Test-first: overview with live status and the main action for every state; verify a table-driven test covers all states
- [ ] 4.2 Test-first: add a world from a found save; verify the original save is unchanged
- [ ] 4.3 Test-first: progress, errors and offline display; verify with `dotnet test tests/Crewtorch.Desktop.Tests`
- [ ] 4.4 Test-first: game icons from Steam's files and starting the game through Steam, or its Steam page when it is not installed; verify a game never starts without a click

## 5. Decisions and history

- [ ] 5.1 Test-first: hand back, takeover, mismatch and wrong-world questions; verify that closing each one changes nothing
- [ ] 5.2 Test-first: history with restore, pin and delete; verify the actions match the player's role
- [ ] 5.3 Add notifications and their settings; verify the three required ones cannot be turned off

## 6. Updates

- [ ] 6.1 Test-first: update gate during hosting, transfer and idle; verify no restart happens while hosting
- [ ] 6.2 Verify an installed version 1 updates to version 2 from a local feed and keeps sign-in, settings and an open mismatch

## 7. Real use

- [ ] 7.1 Verify `dotnet publish -r win-x64` in the mode chosen by the spike starts on a clean Windows without .NET
- [ ] 7.2 Go through every screen with the keyboard only, in both languages; verify nothing is cut off or unreachable
- [ ] 7.3 Owner and friends play an evening with separate backups; verify all saves are accounted for and record the problems found
