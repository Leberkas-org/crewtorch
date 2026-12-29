# Design

## Context

Uses the rules from `Crewtorch.Core` and the messages from `Crewtorch.Protocol`. Runs as one container behind a reverse proxy that handles TLS.

## Goals / Non-Goals

**Goals:**
- One MongoDB node without a replica set is enough.
- Any request can be repeated safely.

**Non-Goals:**
- Clustering, Akka.Persistence, Native AOT, a web interface.

## Decisions

- **One actor per world.** `WorldActor` loads the world document, asks `WorldRules.Decide`, writes the result and then answers. This puts all changes to a world in order. A parent actor starts it on demand and it stops after 10 idle minutes.
- **Database first, then memory.** The actor updates its state only after the write succeeded. If a write has an unknown outcome, the actor restarts and loads again.
- **World document.** Head, session, recent request IDs and everything about versions that can change (kind, pin) live in one document in `worlds`, updated with a filter on its revision number. So even a push, which changes two versions and the head, is one atomic write. The file lists live in `versions` and never change. A file list is inserted first and the world document updated second. A version that no world document knows is adopted when the request is repeated, or removed by cleanup after 24 hours.
- **Own chunks instead of GridFS.** One document per group and SHA-256 in `chunks`, at most 4 MB. GridFS cannot join transactions, and its upload stream does not survive across requests.
- **Groups without an actor.** A group with its members is one document. Conditional updates keep the last admin and make invites work once.
- **Membership is checked in the world actor**, not only in the route, so a removed member cannot slip in a request that was already waiting.
- **One live actor** knows all connections. It reads the current data for every message it sends, so messages need no order between worlds and groups.
- **Files are checked as a whole** when a version is committed, not only their chunks.
- **Invite codes** stand behind the `#` of the link, so browsers do not send them to any server.
- **Safe cleanup.** Asking for missing chunks, uploading and committing all refresh `touchedAt`. Cleanup deletes with a filter on `touchedAt`, so it cannot remove a chunk that was just used.
- **Steam OpenID by hand.** The check is a small number of steps: fixed Steam endpoint, exact return address, required signed fields, `check_authentication` with Steam, one use per answer. The spike decides whether an existing package is better.
- **App proof.** The app sends the SHA-256 of a random secret when it starts and the secret itself when it exchanges the code. Codes last 60 seconds. The return address must be `http://127.0.0.1:<port>/`.
- **Plain WebSocket** at `/v1/live` with source-generated JSON. SignalR's client could not be confirmed as AOT-safe. After connecting, the server sends a full snapshot and then changes. A connection that cannot keep up is closed and reconnects.
- **Presence stays in memory.** After a server restart, hosts are unknown for 2 minutes and then offline until they reconnect. That affects only the display and takeover.
- **Errors** use problem details with the stable codes from `Core`.

## Risks / Trade-offs

- [Takeover becomes possible for up to a minute after a server restart] → For 2 minutes after a start, hosts who have not reconnected are shown as unknown, and only admins can take over.
- [Akka.NET 1.6 is a release candidate] → Only local actors, Hosting and Streams are used, which also exist in 1.5.
- [Steam's sign-in is down] → Existing device tokens keep working.
- [MongoDB grows faster than expected] → The limit per group counts stored chunks, and the health output shows the totals.
