# Design

## Context

The client follows, copies, uploads and places exactly one file per world. Its order of steps after crashes is well tested. A copy of real Schedule I saves (0.3.4 and 0.3.5) showed:

- `SaveGame_<slot>` folders below a folder named after the SteamID64, with 359 to 756 JSON files and 2 to 4 MB.
- `Game.json` has the organisation name and a seed, `Time.json` the playtime in seconds, `Metadata.json` the game version.
- `Players/Player_0` is the host. Guests are in `Players/Player_<SteamID64>`. Each `Player.json` names its player in `PlayerCode`.

## Goals / Non-Goals

**Goals:**
- Reuse the tested steps for uploads, takeovers, mismatches and recovery unchanged.

**Non-Goals:**
- Combining progress of two saves, mods, dedicated servers.

## Decisions

- **One package per version:** the client packs the folder into one file and everything after that handles this file as before. Hundreds of separate uploads would be slow and come close to the server's limit of 1000 files.
- **The same content gives the same package:** files are sorted, not compressed, and have no times. So a hash tells whether anything changed.
- **The package has no host:** when packing, `Player_0` gets the name of its `PlayerCode`. When placing, the folder of the new host becomes `Player_0`. Only folder names change, never the content of a file.
- **A save is finished** when no file has changed for five seconds and every JSON file is complete. The game writes many files one after another, so two seconds are too short.
- **A crash between two files leaves a save that looks complete.** Nobody can detect that. So a save that is finished while the game is closed counts as a play session of its own and never replaces the one before it.
- **Two characters of the same player:** if a save has `Player_0` and also a guest folder of the same player, the guest folder is kept in the package under `Crewtorch/`, where the game does not look. Nothing is dropped.
- **Hidden until it is proven:** the game is only offered when the environment variable `CREWTORCH_PREVIEW` is `1`.
- **Same world:** the seed must be equal and the playtime must not go back.
- **Placing** builds the complete folder next to the slot and then renames it. Moving out works the other way round.
- **Harmful packages:** names are checked like names from the server, and number and total size are limited before anything is written.

## Risks / Trade-offs

- [The format has changed since May 2025] → Task 1.1 looks at a current save before any code is written.
- [The game does not accept a changed host] → Task 1.2 tries it by hand with a friend. Without it, Schedule I is not released.
- [A player who never joined has no character] → Task 1.2 also tries that case. If the game cannot handle it, the player has to join once before hosting.
- [Steam Cloud brings back old folders] → Same rule as for Dirt Town: leave them alone and tell the player.
