# Proposal

## Why

The crew page looks like an admin form: names in a table, empty input boxes for rare tasks, and none of the faces and torches that the rest of the app uses. A few other pages have smaller flaws that make the app look unfinished.

## What Changes

- The crew page shows one crew with its people: a face for everybody, the host on top with the torch, and what the others last played.
- With more than one crew, the crews are entries under "Crew" in the side menu.
- "Invite a friend" is the one main action. Typing a SteamID64 is gone from the app, because a new friend needs a link anyway.
- Somebody can be added to another crew from the menu beside their name.
- Changing roles, removing members and leaving move into menus. Joining or creating another crew moves into a dialog.
- Admins can rename the crew. The server already supports it.
- The only admin of a crew with other members sees why leaving is not possible, instead of an error afterwards.
- Storage is shown as a bar that warns from 90 percent, with a current number.
- Without a crew, the page only offers what the player is allowed to do on this server.
- Looks only: a clear selection when sharing a save, no gap above the faces when nobody hosts, and settings in a sensible order with aligned device columns.
- A dark look beside the light one. It follows Windows unless the player chooses one in the settings.
- Copying the invite link is confirmed on the button, and selected text stays readable.

## Capabilities

### New Capabilities

- `crew-page`: what players see of their crews in the desktop app and how they manage them.
- `appearance`: the light and the dark look of the desktop app.

### Modified Capabilities

None. The rules of the server for groups stay as they are.

## Impact

- `src/Crewtorch.Desktop`: crew page, side menu, dialogs, styles, settings, sharing and the row of faces, with English and German texts.
- `src/Crewtorch.Client`: one new call to rename a crew and one new setting for the look.
- `tests/Crewtorch.Desktop.Tests`: the crew tests change with the page.
- No change to the server, the protocol or the sync logic, and no new dependency.
- The approved mockup is `docs/mockups/desktop/crew.html`.
