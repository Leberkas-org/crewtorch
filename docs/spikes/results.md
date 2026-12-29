# Spike results

## Native AOT app: works

Tested on 29 December 2026 on Windows 11 with .NET SDK 10.0.405, Avalonia 12.2.2, Akka.Hosting and Akka.Streams 1.6.0-rc.1, and Velopack 1.2.161.

- Publishing with Native AOT gave no trim or AOT warnings.
- An actor ran a stream with parallel steps and an async boundary: correct result.
- A WebSocket message with source-generated JSON came back unchanged.
- Installed version 1.0.0 found 2.0.0 in a folder feed, installed it and restarted. All checks passed again in 2.0.0.
- The window appeared after about 0.4 seconds and the app used about 100 MB of memory.
- The app and its native libraries are about 50 MB, the installer is 30 MB. The update between two nearly identical versions was 48 KB.

**Decision:** the desktop app is published with Native AOT.

**For later:** Velopack's installer creates a desktop and a start menu shortcut by default.

## Steam sign-in: in progress

- The server sends the browser to Steam, and Steam answers with its own sign-in redirect.
- A forged answer with a correct form was sent to Steam for checking. Steam did not confirm it, so it was rejected.
- An answer with another endpoint or return address was rejected without asking Steam.
- The one-time state could not be used again, and a made-up code was rejected.
- Still open: a real sign-in, a reused and a changed real answer, and the test behind Traefik.

## Second Steam account: open

See `second-account.md`.

## Steam Cloud: open
