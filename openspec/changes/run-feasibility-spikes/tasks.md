# Tasks

## 1. Second Steam account

- [ ] 1.1 Back up the whole `%APPDATA%\Dirt Town` folder to a dated folder and verify that file count and SHA-256 hashes match
- [ ] 1.2 Write step-by-step instructions for the friend, including their own backup, in `docs/spikes/second-account.md`; verify the owner has read and sent them
- [ ] 1.3 Friend places a copy of the owner's Valley save in a free slot, loads it and hosts it; verify the owner can join
- [ ] 1.4 Friend plays, saves and sends the file back; verify the owner loads it and sees the changes
- [ ] 1.5 Record in `docs/spikes/results.md` who owns the credits and machines after the switch, and verify the result says pass or fail. On fail, stop this change and ask the owner how to continue

## 2. Steam Cloud

- [ ] 2.1 Put a copied save in a free slot, let Steam sync it, move it out with Steam running, then restart Steam and the game; verify whether it comes back
- [ ] 2.2 Repeat with the save moved while Steam is closed; verify whether a conflict dialog appears
- [ ] 2.3 Record the results and the rule the app needs in `docs/spikes/results.md`; verify the test saves are gone and the real saves still match the backup hashes

## 3. Native AOT app

- [ ] 3.1 Create `spikes/aot-app` with Avalonia, Akka.Hosting and Akka.Streams 1.6.0-rc.1; verify `dotnet publish -r win-x64` with `PublishAot` succeeds and the window shows the stream's result
- [ ] 3.2 Add a WebSocket exchange with source-generated JSON; verify the published app shows the reply
- [ ] 3.3 Package version 1 and 2 with Velopack and a local folder feed; verify that installed version 1 updates itself to version 2
- [ ] 3.4 Record trim warnings, app size and the decision for or against AOT in `docs/spikes/results.md`; verify the decision names its evidence

## 4. Steam sign-in

- [ ] 4.1 Create `spikes/steam-login` with a server and a console app; verify locally that the app receives the correct SteamID64
- [ ] 4.2 Verify that a changed answer and a reused answer are both rejected
- [ ] 4.3 Owner runs the server behind Traefik on the test subdomain; verify sign-in works from another network, then remove it

## 5. Conclusions

- [ ] 5.1 Update the overall design and the later OpenSpec changes with the results; verify `openspec validate --all --strict` passes and the owner has approved the updates
