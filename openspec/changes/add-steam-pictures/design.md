# Design

## Context

See proposal.md for the reasons. `SteamClient` already talks to Steam during sign-in and asks for names only when a key is set. Steam's public profile page answers as XML for a SteamID64 and contains the address of the picture, without a key and even when the profile is only visible to friends. This was tried on 2027-01-01. Steam does not document it, so it can end at any time.

## Goals / Non-Goals

**Goals:**
- Failing is normal: every step may fail without a trace in the app except for the letter.

**Non-Goals:**
- Using the Web API for pictures, uploading own pictures, animated pictures and frames, and a setting to turn pictures off.

## Decisions

- **The server asks, not the app.** Otherwise every PC would tell Steam whom it plays with, and every app would need its own handling of limits and changes.
- **A background service does the work.** Signing in only tells it which player to look at next. Every hour it looks at players whose last look is older than a day, one after another with a pause in between. A refusal because of too many requests ends the round. The time of the look is stored even when it failed, so Steam is never asked again and again.
- **Who is looked up:** members of a crew, including those added by SteamID64 who have never signed in.
- **Storage:** a collection `pictures` with the SteamID64, the SHA-256 of the image, its bytes and the time of the last look. Pictures of players who are in no crew any more are removed by the housekeeping.
- **The protocol carries the hash.** `Player` gets an optional `Picture`, which is null for an older server and ignored by an older app. `Views` fills it in the same place as the name. `GET /v1/pictures/{hash}` returns the image to signed-in players. The hash makes the answer cacheable for good, and a changed picture is simply another hash.
- **A change is announced** in the same way as a changed name, so open apps show it at once.
- **Checks on the server:** HTTPS only, hosts that end in `.steamstatic.com`, no redirects, at most 256 KB, and the first bytes of a JPEG or PNG. The XML is read without DTDs. Steam's standard picture counts as none.
- **The app keeps files named by their hash** in its data folder, checks the hash when it loads one, and removes files nobody refers to when it starts. Loading happens once per hash and never on the UI thread.
- **One control for a face.** The circle is drawn in two places today. It becomes one control with a letter, an optional picture and the mark of the host, in the way `GameIcon` already falls back to a letter. The host gets a strong ring around the picture, because the dark circle is no longer visible behind it.

## Risks / Trade-offs

- [Steam changes or ends the public page] → Pictures found earlier stay and new players get a letter. The Web API can be added later behind the same service.
- [Steam limits requests] → One request for each player and day, with pauses. The round ends at the first refusal.
- [A picture is not suitable] → It is public on Steam anyway and only the crew sees it in the app.
