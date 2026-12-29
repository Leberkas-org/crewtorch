# Crewtorch: design

Status: approved on 29 December 2026. Nothing is built. The work is split into changes under `openspec/changes`.

The product is called Crewtorch. The logo and icons are in `docs/brand`.

## Intent

In many co-op games only the host keeps the world. When that person is away, nobody else can continue it, and passing save files around by hand sooner or later overwrites somebody's progress.

The app and a small self-hosted server let a group of friends share a world, so any of them can host it next. Dirt Town is the first game. The core must not know anything about Dirt Town, because the same problem exists in many games.

What matters most, in this order:

1. No save is ever lost or silently overwritten.
2. Everyone can see who is hosting right now.
3. When something is unclear, a person decides. The software never guesses.

## Goals (first version)

- Groups with members and admins; many groups on one server.
- Sign-in through Steam.
- Shared worlds with a history, restore and pinned versions.
- Live status: who is hosting, whether the game runs, player count, last save.
- Upload after every finished save while hosting.
- Manual takeover, and a push or pull choice on a mismatch.
- Dirt Town support on Windows.
- Self-hosting with Docker behind an existing reverse proxy.
- App updates through Velopack.

## Non-goals (first version)

- A public server run by us. Groups are built in so that this stays possible.
- A second game. It comes right after (Schedule I, before the desktop app), to prove the core is general.
- Linux and Steam Deck. The code must not block them.
- Game definitions made by the community.
- Installing or syncing mods.
- A Join button and a web status page.
- Running the game on a server, or changing the game in any way.

## Anti-goals

- Releasing a world automatically because the host crashed or went offline.
- Merging two saves.
- Overwriting or deleting a file in a game folder that the app did not put there.
- Blocking the game's own saving on the network.

## Decisions made by the owner

- Our own server and our own app, not a fork.
- One .NET desktop app with its own window and tray icon, built with Avalonia.
- Velopack for updates.
- Akka.NET and Akka.Streams, version 1.6.
- MongoDB as the database.
- Self-hosted first, open for everyone, several games.
- Licence: AGPL-3.0.
- A person takes over or the group waits. On a mismatch the user picks push or pull.
- Normal local files with an upload after each save, instead of a virtual file system.

## Approaches considered

| Approach | Trade-off | Result |
|---|---|---|
| One .NET desktop app | One language and shared rules; every UI change needs an app update | Picked |
| Background program plus a website on the server | UI updates centrally; a hacked server could change files on people's PCs, and there is no UI when the server is down | Rejected |
| Desktop app with a web UI (Tauri) | Easier styling; adds Rust and TypeScript, and the sync rules exist twice | Rejected |

Also rejected: a virtual file system that writes straight to the server. A dropped connection during a save could damage it, the game could stall during uploads, and WinFsp needs a driver on every PC.

## Constraints and findings (29 December 2026)

- **Akka.NET 1.6** is at `1.6.0-rc.1`, published 27 December 2026. It targets .NET 10 only. Its docs list local actor systems, Akka.Hosting and the Akka.Streams DSL as working under Native AOT.
- **MongoDB.Driver** (3.14.2) has no Native AOT support as far as third-party reports show (ticket CSHARP-4840; the ticket itself was not checked). The server therefore runs on the normal JIT runtime. Only the app is published with AOT.
- **Avalonia and Velopack under AOT** still have to be proven together (see Spikes). If AOT fails, the app ships self-contained without it. Nothing else in this design depends on AOT.
- **SignalR's client** could not be confirmed as AOT-safe. The live connection uses a plain WebSocket with source-generated JSON.
- **Traefik** has a default read timeout of 60 seconds in recent versions, and other proxies limit request size. No request may therefore carry a whole save.

Facts about Dirt Town, from the logs on the owner's PC and from the MIT-licensed Dirt Town Sync project:

- Saves are at `%APPDATA%\Dirt Town\<account id>\saves\`. The account ID is the SteamID64 minus 76561197960265728.
- One world is one file: `<site>.save`, `<site>.2.save`, `<site>.3.save` and so on. The game takes the lowest free number.
- A save starts with `DIGSAVEG`. The owner's Valley world is about 30 MB. The body is already compressed.
- The game autosaves about every 5 minutes, and when leaving the site.
- The log (`dirttown.log`) has lines for a finished save (`save: wrote <path>`), hosting (`net: hosting on Steam`), players joining and leaving, and leaving the session. The wording can change with any game update.
- The `saves` folder is synced by Steam Cloud.

## Terms

- **Group:** people who share worlds. Members are Steam accounts with the role admin or member.
- **World:** one shared save of one game, with a name.
- **Version:** an immutable copy of a world's files. It records its parent version, author, time, game build and kind.
- **Head:** the version the next host gets.
- **Hosting session:** the right to add versions to the head. A world has at most one.
- **Run:** one start-to-exit of the game while hosting. A session can contain many runs.
- **Side copy:** a version that is not on the head's line, kept so that nothing is lost.

## How it behaves

### Hosting

1. The member clicks **Host**. This needs a connection to the server and a closed game.
2. The server opens a hosting session, or answers with who is hosting.
3. The app downloads the head into its own library folder, checks every hash, then places the files in the game's folder in a free slot.
4. The app says which entry to load in the game.
5. After each finished save the app uploads a new version, and the head moves to it. While offline, the app keeps the newest finished save and uploads it later.
6. When the game closes, the app uploads the last save and asks whether to hand the world back.
7. After **Hand back**, and once the server has confirmed the last version, the app moves the files from the game folder into its library folder. The session ends.

A setting switches step 5 to uploading only when the game closes.

If the app cannot prove that a file belongs to the shared world, it leaves the file alone and says so.

**A different world in the same slot.** Dirt Town saves carry no world ID, and the game reuses free slot numbers. Uploading stops and the app asks a person when the placed file disappears, when the site or ground stamp in the header changes, or when the save's tick is lower than in the last known version. The game definition names such checks per game. Until someone answers, the head stays as it is.

### Takeover

- A session never ends by itself, however long the host is gone.
- **Take over** is available to every member when the host is offline, or online with the game closed and nothing left to download or upload. The app names the host, the last contact and the last uploaded save, and asks for confirmation.
- While the host is online and preparing, playing or uploading, only the host or a group admin can end the session. The admin sees which of these it is.
- After a takeover, the last version the old host uploaded is the head.
- The old host's app shows at once, or on reconnect, that the session was taken over. If its copy has no unsent changes, the app moves it to the library folder as soon as the game is closed. If the game is still running, the app warns that this is no longer the shared world, and uploads the last save of that run as a side copy.

### Mismatch

A mismatch exists when this PC has changes that are not on the server and it no longer holds the session, whether or not the head has moved. The app uploads those changes as a side copy first, so they are safe whatever happens next. Then it shows both versions with author, time and size, and asks:

- **Push mine:** my version becomes the head. The previous head stays in the history as a side copy.
- **Pull theirs:** the head is used. My version stays in the history as a side copy.

If somebody else is hosting at that moment, **Push mine** is disabled and the app says why. The current host is told that a save with newer progress has turned up, so both can agree before playing on. If the current host has not played yet, they can hand the world back unchanged, and the push becomes possible.

Closing the question decides nothing. The local version stays where it is, and the app keeps showing that a choice is open.

### History

- The server keeps the last 10 runs, all pinned versions, and side copies for 30 days. The head is always kept. The numbers are server settings.
- Within a run, each upload replaces the previous one, so autosaves do not push out older runs. A host who never hands back still gets one version per run.
- **Restore** makes a copy of an old version the new head. The current head stays in the history. It needs a world that nobody is hosting.
- Every member can restore and pin. Only admins can delete a version or a world, or remove a member. The head cannot be deleted.

### Adding a world

The member picks a save the app found for a supported game and gives it a name. The app uploads a copy. The original file stays in the game folder as the member's private save, and the app points out that it is no longer the shared world.

### Leaving and removal

Removing a member revokes their devices for that group. If they are hosting, the admin sees a warning first, and the last uploaded version stays the head. Their local files are not touched.

## Architecture

One repository, .NET 10, central package management.

| Project | Contents |
|---|---|
| `Core` | Domain types and sync rules as pure functions; no I/O, no Akka |
| `Protocol` | Request, response and live messages with source-generated JSON |
| `Games` | Game definitions, slot rules, log readers |
| `Client` | Client actors, transfers, local state; no UI |
| `Desktop` | Avalonia window, tray, Velopack start-up |
| `Server` | ASP.NET Core API, server actors, MongoDB |

### Server

- One `WorldActor` per active world handles all changes to that world one after another: sessions, commits, restore, retention. It loads its state from MongoDB and stops when idle.
- One actor knows the open WebSocket connections, sends live events to the members of each group and notices silent hosts.
- A group with its members is one document, changed by conditional updates.
- MongoDB documents are the source of truth. There is no event sourcing, because the version history already is the record that matters, and plain documents are easier to back up and inspect.
- One server process, no cluster. Every head change is also a conditional update on the expected head, so a second process started by mistake cannot corrupt a world.

### Storing saves

Files are split into 4 MB chunks. A version lists its files, and each file lists its chunk hashes (SHA-256). Each chunk is one MongoDB document, stored once per group.

**Why not GridFS:** GridFS also splits files into documents, but it cannot take part in transactions, and its upload stream does not continue across requests. With our own chunks, a request never exceeds 4 MB, an interrupted upload resumes, unchanged parts are never sent twice, and each write is atomic. Chunks stay well below MongoDB's 16 MB document limit.

A commit works like this:

1. The app asks which chunks are missing. The server refreshes the "last touched" time of those it has.
2. The app uploads the missing chunks. The server checks each hash.
3. The app commits the version with its session and expected parent.
4. The world actor touches all chunks, checks that they exist, inserts the version, then moves the head with a conditional update.

If the server stops between inserting and moving the head, the app's retry finds the version by its client-generated ID and finishes the job. No multi-document transaction is needed, so a single MongoDB node without a replica set is enough.

A cleanup job deletes chunks that no version uses and that were not touched for 24 hours. The time is part of the delete filter, so a chunk that was just touched cannot be deleted.

### Collections

`users`, `devices`, `groups` (with members), `invites`, `worlds` (with head, current session and version list), `versions` (file lists), `chunks`, `loginAttempts`.

### API

HTTPS, JSON, all under `/v1`, with a device token in the `Authorization` header.

- Sign-in: start, Steam callback, exchange code, sign out, list and revoke devices.
- Groups: create, list, rename, members, roles, invites.
- Worlds: list, add, rename, delete.
- Hosting: take, take over, hand back.
- Versions: list, commit, restore, pin, get file list.
- Chunks: find missing, upload, download.
- `/v1/live`: WebSocket for presence and events.
- `/health`.

Every retryable change carries a client-generated ID and gives the same answer when repeated.

The app and the server exchange versions on connect. A server can state a minimum app version. An app below it cannot start hosting and asks for an update. It can always finish what it started: committing, uploading side copies and handing back stay compatible within `/v1`.

### Live status

The app reports its state (preparing, playing, uploading, waiting), game running, hosting in game, player count, time of the last finished save. The server pings every 30 seconds and shows a host as offline after 90 seconds without an answer. This only changes what people see and whether takeover is offered.

### App

- An actor per server connection, per shared world and per watched game. The world actor is an explicit state machine: idle, taking, downloading, placed, playing, uploading, handing back, taken over, needs a decision.
- Before every step that touches files, the app writes the intended step to a local state file with an atomic replace. After a crash it continues or undoes that step.
- Files are written next to their target and then renamed. Files are never moved out of the game folder before the server has confirmed the version.
- Akka.Streams runs the transfers: read, split, hash, skip known chunks, upload three at a time. Retries use growing delays.
- A save counts as finished when its size and time stay unchanged for 2 seconds and it can be opened for reading. The app copies it, and discards the copy if the file changed meanwhile. The log line only makes this faster and is never required.

### Game definitions

A JSON file per game, embedded in the app: ID, name, Steam app ID, process name, save folder, which files form one world, slot naming, how to recognise a valid save, and optionally the name of a log reader. Log readers are C# classes. If a log reader finds nothing it knows, the app still works and only shows less.

If a game has no free-slot rule and the target exists, the app does not place the world. It asks whether to move the existing save to its library folder first.

The app reads the game build. If a version was written by a newer build than the one installed, the app warns before placing it.

### Sign-in and access

1. The app opens the server's sign-in page in the browser with a one-time challenge and listens on a local port.
2. The server sends the user to Steam's OpenID page and verifies the answer with Steam: endpoint, return address, signed fields, and that the answer is used only once.
3. The browser returns a short-lived code to the local port. The app exchanges it, with the secret behind the challenge, for a device token.
4. The server stores only the token's hash. On Windows the app stores the token with DPAPI.

Steam only confirms the SteamID64. On first sign-in the user enters a display name. If the server owner sets a Steam Web API key, the server uses the Steam name instead.

People join a group in two ways: an admin adds their SteamID64, or sends an invite link that works once and expires after 7 days. The Steam account that signs in with it becomes the member.

The server owner lists server admins by SteamID64. A setting decides whether only they or every signed-in user can create groups. The default is only they.

### Limits and safety

- Settings for the largest version (default 1 GB) and storage per group (default 20 GB). When a group is full, nobody can start hosting or add a world, and nothing old is deleted to make room. A session that is already open can finish, and side copies are still accepted, up to four times the largest version size over the limit. Admins make room by deleting versions.
- File names from the server are treated as untrusted. The app accepts only relative paths that match the game definition and stay inside the target folder, and refuses links.
- Rate limits on sign-in and invites.
- Tokens, codes and invite links are never logged.

## Deployment

- A Docker image for amd64 and arm64 on GHCR, running as a non-root user.
- An example compose file with the server and MongoDB, and Traefik labels. MongoDB has no published port.
- Configuration through environment variables. The server refuses to start without its public URL.
- Backup is a `mongodump` with the server container stopped, so versions and chunks match. The docs explain backup and restore. A server command checks that every version has all its chunks.
- After a restore, the server may know less than the players. The app keeps the last handed-back copy of each world in its library folder for 30 days. If the server's history does not contain it, the app offers to upload it as a side copy, and a person decides whether to restore it as the head.

## Builds and updates

- GitHub Actions: build, test and format check on every pull request.
- A version tag publishes the server image and the Velopack packages as a GitHub Release.
- The app checks for updates at start and once a day. It never applies one while a world is hosted or a transfer is running.
- The installer is unsigned at first, so Windows shows a warning.

## Testing

- **Sync rules:** plain unit tests, plus a simulation that runs random actions, crashes and disconnects on several clients. It checks one property above all: every finished save the app saw is still in the history, in a library folder or in the game folder, within the retention rules.
- **Server:** API tests against a real MongoDB in a container, including two members clicking Host at the same moment, a takeover during the last upload, a full group, repeated requests, and cleanup running during a commit.
- **Actors:** Akka.TestKit for the state machines.
- **App files:** a fake game that writes saves slowly, half-writes them and changes them during copying.
- **End to end:** two headless clients and one server passing a world back and forth.
- **Log readers:** tests against recorded log extracts without personal data.

## Spikes before the real work

Throwaway code. Each can change the design.

1. **AOT:** Avalonia, Akka.Hosting, Akka.Streams, Velopack and a WebSocket in one AOT-published app that updates itself.
2. **Another Steam account:** a Valley save from one account, placed in a different slot, loads and can be hosted by a second account. The project depends on this. It needs a friend with the game.
3. **Steam Cloud:** what happens when the app moves a save out of `saves`. If Steam brings it back, the app needs a rule for that.
4. **Steam sign-in** from the app through a server behind Traefik.

## Order of work

1. The spikes.
2. `Core`, `Protocol` and the simulation tests.
3. The server with sign-in, groups, worlds, versions and hosting.
4. The client without UI, with Dirt Town.
5. The desktop app.
6. Images, installer, updates and docs.

## Left to the builder

Class and message names, exact routes, MongoDB indexes, window layout within the behaviour above, retry timings, and libraries for tests. Akka.NET is pinned to the release candidate and moves to the stable 1.6 when it is out.
