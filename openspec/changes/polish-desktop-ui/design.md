# Design

## Context

See proposal.md for the reasons and `docs/mockups/desktop/crew.html` for the approved look. Today `CrewsModel` shows all crews below each other, and `QuestionModel` can only show texts, versions and buttons. The server sends a group again when its members or its name change, but not after an upload, so the storage number in the app can be old.

## Goals / Non-Goals

**Goals:**
- Reuse the faces, the torch and the question over the window instead of inventing new parts.
- Everything stays reachable with the keyboard and fits at 820 pixels in both languages.

**Non-Goals:**
- Showing who is online. The server only knows this about hosts.
- Steam pictures, deleting a crew, and any change to the server.

## Decisions

- **The page holds one crew.** `CrewsModel` gets the chosen group id, and `AppModel` offers the entries of the side menu, which are empty for fewer than two crews. "Crew" itself opens the crew that was shown last, or the first one. Entries are only built again when crews change, so the keyboard focus stays. The side menu scrolls when there are many crews. Tabs on the page were rejected by the owner.
- **Members are derived from `AppModel.Worlds`.** The host and the last player are already known for every save. The page therefore also refreshes when a save changes, not only when the groups do. Member rows are compared before they are replaced, for the same reason as above. When somebody was the last to play several saves, the latest one is shown.
- **Dialogs are questions with a form.** `QuestionModel` gets an optional form, which is a page model shown through the existing data templates. Shade, Escape and the keyboard staying inside come for free. The first input gets the focus. Separate windows would need all of that again.
- **Errors of a form are shown in the form.** The notice bar lies behind the shade. Forms therefore catch the sentence themselves, keep the input and stay open.
- **Every opened invite dialog creates a new link.** A link works once, so an older one may already be used. The link is copied with a button and not by itself.
- **Menus are flyouts of the "···" button** with the name of the member or crew for screen readers. The reason why the only admin cannot leave is text in the menu, because a disabled entry cannot get the focus. An only admin without other members sees the same, as the server refuses that too.
- **The storage number is loaded** with the existing request for groups when the page opens and when the current version of one of the crew's saves changes while it is open. Until there is an answer, the last known number is shown. Sending it after every upload would change the server and wake up every client for a number that is rarely looked at.
- **Adding to another crew uses the existing route by SteamID64**, which the app knows for every member. There is one menu entry for each crew instead of a further dialog. A notice confirms it, because nothing changes on the page that is shown. The form to type a SteamID64 was removed at the wish of the owner; the route and the command line keep it.
- **Renaming uses the existing route** of the server with one new method in `ServerApi`.
- **Small fixes:** the selected save gets the light background and a dark outline through the list styles. The space for the torch only exists while somebody holds it. Settings begin with a group for language and starting with Windows, followed by uploads, notifications, devices and the app itself. Device rows share their column widths.
- **Two looks through theme dictionaries.** Colors are named after their use and looked up dynamically, so a change is visible at once without building the window again. The side menu, the logo and the notifications are dark in both looks. The setting is stored as "light" or "dark", and nothing stored means the look of Windows.
- **The color of a face comes from the SteamID64.** When somebody earlier in the crew already has it, the next free color is taken, so that a crew never shares one before all are used. The order of joining decides, so new members do not change the colors of the others. White letters are readable on all of them, which allows the same colors in both looks. The host is marked by a strong ring and the torch.

## Risks / Trade-offs

- [Actions in menus are harder to find] → They are rare, and the one frequent action is the main button.
- [A question, such as the one after the game closes, waits behind an open dialog] → This is already so for every question, the notification still appears, and nothing is released without an answer.
- [Row heights change when somebody starts to host] → Only the row of the save or member concerned grows.
- [The number may include versions that were deleted but not cleaned up yet] → It is the number the server uses for its limit, so it is the honest one.
