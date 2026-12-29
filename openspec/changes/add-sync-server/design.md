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
- **World document.** Head, session and recent request IDs live in one document in `worlds`, updated with a filter on its revision number. Versions live in `versions`. A new version is inserted first and the world document updated second. A version that no world document knows is adopted when the request is repeated, or removed by cleanup after 24 hours.
- **Own chunks instead of GridFS.** One document per group and SHA-256 in `chunks`, at most 4 MB. GridFS cannot join transactions, and its upload stream does not survive across requests.
- **Safe cleanup.** Asking for missing chunks, uploading and committing all refresh `touchedAt`. Cleanup deletes with a filter on `touchedAt`, so it cannot remove a chunk that was just used.
- **Steam OpenID by hand.** The check is a small number of steps: fixed Steam endpoint, exact return address, required signed fields, `check_authentication` with Steam, one use per answer. The spike decides whether an existing package is better.
- **App proof.** The app sends the SHA-256 of a random secret when it starts and the secret itself when it exchanges the code. Codes last 60 seconds. The return address must be `http://127.0.0.1:<port>/`.
- **Plain WebSocket** at `/v1/live` with source-generated JSON. SignalR's client could not be confirmed as AOT-safe. After connecting, the server sends a full snapshot and then changes. A connection that cannot keep up is closed and reconnects.
- **Presence stays in memory.** After a server restart, hosts count as offline until they reconnect. That affects only the display and takeover.
- **Errors** use problem details with the stable codes from `Core`.

## Risks / Trade-offs

- [Takeover becomes possible for up to a minute after a server restart] → For 2 minutes after a start, hosts who have not reconnected are shown as unknown, and only admins can take over.
- [Akka.NET 1.6 is a release candidate] → Only local actors, Hosting and Streams are used, which also exist in 1.5.
- [Steam's sign-in is down] → Existing device tokens keep working.
- [MongoDB grows faster than expected] → The limit per group counts stored chunks, and the health output shows the totals.
