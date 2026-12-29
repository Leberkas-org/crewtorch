# Tasks

## 1. Check first

- [ ] 1.1 Look at a copy of a save from the current game version; verify that the facts in the design still hold or correct the design
- [ ] 1.2 Owner and a friend change the host of a copied save by hand, also with a player who never joined; verify both keep their characters

## 2. Folder saves

- [x] 2.1 Test-first: pack and unpack folders; verify the same content always gives the same hash and harmful names are refused
- [x] 2.2 Test-first: follow a folder while a fake game writes it slowly, crashes or changes nothing; verify only finished saves are reported
- [x] 2.3 Test-first: place and move out a folder with a crash after every step; verify it is always complete in exactly one place
- [x] 2.4 Run the existing scenario and recovery tests with a fake folder game as well; verify all pass for both kinds

## 3. Schedule I

- [x] 3.1 Test-first: read saves, tell them apart and find a free slot; verify with extracts without personal data
- [x] 3.2 Test-first: change the host in both directions, with several guests and with a player who never joined; verify no character is lost
- [x] 3.3 Add the game to `games.json`; verify the command-line client shares a copy of a real save and places it again unchanged

## 4. Proof

- [x] 4.1 Run 100 random handovers with a fake folder game; verify every finished save is accounted for
- [ ] 4.2 Owner and a friend pass a copy of a real save back and forth twice; verify progress and characters
