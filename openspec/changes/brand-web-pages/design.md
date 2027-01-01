# Design

## Context

See proposal.md for the reasons and `docs/mockups/web/index.html` for the approved look. The yellow bar of the mockup is not part of the pages.

`Pages.cs` builds both server pages in one string. The page at the end of a successful sign-in comes from the desktop app, which answers on a local port (`SteamSignIn.cs`). Errors become JSON in `ProblemResults.Handle` and, for the rate limit, in `AuthRoutes.AddLimits`. The app opens `/v1/auth/start` in the browser, and Steam sends the browser to `/v1/auth/callback`; the app itself calls neither. The invite code stands behind the `#`, so it never reaches the server.

## Goals / Non-Goals

**Goals:**
- One frame for all pages, so that the server and the app cannot drift apart.
- Each page is one answer without further files.

**Non-Goals:**
- Other languages than German and English, which are those of the app.
- A button that opens the app from the browser, and any sign-in or status on the web.
- Own fonts. Windows has the heading font of the app, and other systems use their closest one.

## Decisions

- **The frame lives in `Crewtorch.Protocol`** as `WebPage`, next to `SourceLink`, because the server and the client both use that library. It takes a title, the content and an optional script, and returns the whole document with styles, logo and tab icon. A project of its own would be too much for one class. A copy in each place would drift.
- **Everything is inline.** The page of the app has no server for further files, and one answer needs no caching rules. Styles, logo and the script are files that are embedded into the assemblies, so editors understand them. Reading embedded files works with Native AOT.
- **A strict content security policy** allows nothing except the styles and the script of the page by their SHA-256 and the tab icon as a data address. That enforces "nothing from other sites". Inline `style` attributes do not work with it, so the picture uses SVG attributes and classes. `Referrer-Policy: no-referrer` keeps sign-in addresses away from linked sites, and the pages at the end of a sign-in are not cached.
- **The address decides whether an error is a page.** The two sign-in addresses are marked with endpoint metadata, and `ProblemResults` writes a page for them, with the same status code as now. The `Accept` header was rejected, because the same address would then behave in two ways without anybody needing the second.
- **The error page has one sentence for every refused sign-in**, because the one of the problem only repeats the heading. Too many attempts and problems of the server keep their own sentence, which says what to do.
- **`SourceLink` also gives the plain address**, for the project link and the releases. The button opens the list of releases, because GitHub's address for the latest one does not work while there are only pre-releases. GitHub is recognised by the host `github.com`.
- **The server brings the Impressum and the privacy policy along.** What is processed is decided by the software and not by the owner, so every owner would have to write the same text and could easily get it wrong. Only the contact details differ. Both are in German and English, like all pages.
- **The Impressum names only rules that apply.** Content of the users is covered by the Digital Services Act of the EU, which replaced the old sections about liability in German law. A person responsible for journalistic content (§ 18 Abs. 2 MStV) is not needed, because there is none. Owners who want to name one can write it into their details.
- **One language on a page.** Every address follows the language of the browser, and `/de` or `/en` behind it fixes it. Both languages below each other were rejected by the owner. Links on a page stay in its language, so a choice lasts without a cookie. The script carries the invite code over to the other language and leaves the language out of the copied link.
- **The pages at the end of a sign-in have no link to the other language**, because their addresses work only once.
- **Two settings.** `CREWTORCH_IMPRINT` holds the contact details and `CREWTORCH_PRIVACY` additions to the policy. Either is a web address of an own page instead when it begins with `http://` or `https://`. One setting for each of name, street and mail address was rejected, because addresses differ and lines are easier to write. A line break is a real one or the two characters `\n`, since not every tool for containers can pass real ones.
- **The texts are files** in `src/Crewtorch.Server/Web` with placeholders, which are filled in one pass so that nothing in a setting can act as a placeholder. Retention and the source of the names come from the settings.
- **A test lists everything the database stores.** It fails when a collection or a field is added, and says to look at the policy. Otherwise the text would become wrong without anybody noticing.
- **Without any contact details there is neither link nor warning.** What a server needs depends on who uses it and where, which the server cannot know. The page of the app after signing in has neither, as it runs on the PC of the player.
- **The link is called "Impressum"** and not "Imprint", because that is the word people in Germany look for.
- **The picture is drawn by the script** from a list of scenes, each with a host and who is online. Without scripts the page has no picture, and the text says everything needed. Moving on waits while the picture is hovered, has the keyboard focus or is not visible. With less motion the second scene stands still.
- **Without scripts the invite page shows the sentence about the address bar.** The script replaces it with the button, or with the message about a missing code.

## Risks / Trade-offs

- [The texts are not legal advice and can miss something] → They only say what the software does. The guide for hosting says to have them checked, and an own page can replace each.
- [Accounts cannot be deleted in the app] → The policy tells players to ask the owner. Deleting accounts is a change of its own.
- [A change to a style or script without a new hash would break the page] → The hashes are computed from the same text that is sent, and a test compares them.
- [Copying needs HTTPS, and a server at home may not have it] → The button then says to copy from the address bar.
- [Tests in the repository run no browser] → They check the answers of the server. The script is checked once in a real browser, which is a task.
- [The page after signing in changes only with an app update] → Both versions work with every server.
