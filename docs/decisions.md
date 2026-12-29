# Decisions made while you were away

Each point says what was decided and why. If you want one changed, name its number.

## Order and scope

1. **The desktop app came before Schedule I.** Without the app nobody can use either game.
2. **Schedule I is built, but switched off.** It was only tested with made-up saves. It needs a save from the current
   game version and one change of host between two real accounts first.

## Desktop app: how it behaves

3. **Autostart is off** until you turn it on. The mockup showed it on.
4. **"A friend starts hosting" is announced, "a save is free again" is not.** Both can be changed in the settings.
   Failures, takeovers and decisions are always announced.
5. **After the game closes, the app asks whether you are done,** but only when the last save is uploaded. No answer
   means you keep hosting.
6. **Questions appear inside the window.** Closing one, or pressing Escape, changes nothing. In questions about
   removing something, Enter means Cancel.
7. **Announcements are own small windows,** not Windows notifications, because those need more setup in the installer.
   A game in exclusive fullscreen can hide them.
8. **Normal Windows title bar** instead of the dark one in the mockup. The logo is at the top of the menu.
9. **Without a connection at the start,** the app shows the saves it knew last, but not who is hosting.
10. **Admins can take over from somebody who is busy.** Members can only do it when the host is idle or offline.
11. **Only https addresses are accepted,** except on your own PC.
12. **Saves the app has put into the game are not offered for sharing again.**
13. **Unknown messages from a newer server appear in English.**

## Desktop app: added to the mockup

14. Create a crew (only shown if the server allows it), join another crew with a link, a page for players without a crew.
15. Turn an admin back into a member. Confirmations before removing, leaving, and signing out while hosting.
16. "Stop hosting" in the question about an older game version. "You are hosting on another PC" as a state of its own.
17. **Not included: deleting a whole shared save.** The server can do it, the app has no button yet. Do you want one?

## Updates

18. **Updates install at the next start or when you click "Restart now",** never while you host or something uploads.
    An open decision between two versions does not block an update.
19. **The address for updates comes from the release build.** A build you make yourself never looks for updates.

## Technology and names

20. **The commands of the CLI were renamed** to the approved words: `saves`, `create-crew`, `share`, `stop-hosting`,
    `use-mine`, `use-theirs`.
21. **The app is native code.** The installer has 30 MB, and no .NET is needed.
22. **Every branch builds on the one before.** Nothing was pushed, and nothing is public.
