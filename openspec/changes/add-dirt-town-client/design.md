# Design

## Context

Builds on the core rules and the server API. The spikes decide two things here: whether saves work across Steam accounts, and how Steam Cloud reacts when files are moved.

## Goals / Non-Goals

**Goals:**
- Every file step can be interrupted at any point without losing a save.
- No Dirt Town knowledge outside `Crewtorch.Games`.

**Non-Goals:**
- User interface, Linux and Steam Deck, mods, a second game.

## Decisions

- **Actors:** one per server connection, one per shared world, one per watched game. The state machine is a pure function, `Planner.Next`: from the notes on disk, the last known server state and whether the game runs, it returns the one next step. The actor carries it out, writes the result to the notes and asks again. After a crash the same notes give the same step. All file and network work runs outside the actor and reports back as a message.
- **Written intent.** Before a file step, the app writes the step, paths and expected hashes to `state.json` in the world's library folder, using a temporary file and an atomic replace. At start it compares the files with the intent and finishes or undoes the step.
- **Copy, check, then remove.** Moving between folders is always copy, compare hashes, then delete the source. The game folder and the library can be on different drives, where a move is not atomic.
- **Reading without blocking.** Files are opened with sharing for read, write and delete. A copy counts only if size and time are the same before and after.
- **Finding changes:** the size and time of the one placed file are checked every second. That costs nothing and, unlike a file watcher, cannot miss an event. A file is finished after 2 unchanged seconds.
- **Ownership** is known from the intent file: slot, last known hash and progress. A file with any other content than the last known one must pass the game's continuity check.
- **Dirt Town continuity check:** same signature, site and ground stamp in the header, and a tick that is not lower than the last known one.
- **Steam account folder:** SteamID64 minus 76561197960265728.
- **Transfers** are Akka.Streams graphs: read 4 MB, hash, ask in batches what is missing, upload three at a time, commit. Delays between retries grow up to 5 minutes.
- **Game definitions** are JSON files embedded in `Crewtorch.Games`. Validity check, continuity check, slot rule and log reader are C# classes named in the definition. A pure data format would be nicer for community games, but one game is too little to design it from.
- **Command-line client** for end-to-end tests, instead of testing only through the later window.

## Risks / Trade-offs

- [Windows does not let a game rename a new file over one that is being read] → Dirt Town sets the old save aside and writes a new file, which works. The app reads only after 2 unchanged seconds and for a few milliseconds. Check this again for every new game.
- [The game changes its save header] → The validity check fails safely: uploads stop, the save stays where it is, and the player is told.
- [Steam Cloud restores a moved file] → The app does not know that file any more, so it leaves it alone and warns that an old copy is back. The spike may add a better rule.
- [Antivirus or backup tools lock files] → Steps are retried, and nothing is deleted before the copy is confirmed.
- [Library folders fill the disk] → One handed-back copy per world, removed after 30 days.
