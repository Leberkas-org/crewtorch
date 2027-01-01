# Proposal

## Why

The pages people see in the browser are bare text, although the invite page is often the first thing a new friend sees of Crewtorch. That page does not even say where to get the app, nothing explains what Crewtorch is for, and a failed sign-in shows raw JSON.

## What Changes

- The home page says what Crewtorch does: keep playing when the host is offline. It offers the app for Windows and links to GitHub with its icon.
- An animated picture shows friends who play through the online game while the Crewtorch server only shares their save, also when some or all of them are offline.
- The invite page leads through two steps: get the app, then copy the invite link with a button. It says so when the link has no invite code.
- Signing in ends on a page in the same look, whether it worked or not.
- The owner of a server gives their name, address and mail address once. The server then has an Impressum and a privacy policy, in German and English, and every page links to them. What the policy says follows from what the software does and from the settings.
- The owner can add to the privacy policy what only they know, such as their hosting company, or use pages of their own for both.
- All pages are in German or English, as the browser prefers, with a link to the other language.
- All pages have the logo, a browser tab icon, and a light and a dark look that follows the browser.
- The pages load nothing from other sites.

## Capabilities

### New Capabilities

- `web-pages`: what people see who open a Crewtorch server, an invite link or the end of a sign-in in their browser.

### Modified Capabilities

None. Signing in and invites work as before.

## Impact

- `src/Crewtorch.Server`: the home and invite pages, and how the two sign-in addresses that a browser opens report errors. All other addresses keep their error format.
- Two new optional settings, `CREWTORCH_IMPRINT` and `CREWTORCH_PRIVACY`, in the server, `deploy/compose.yaml`, `deploy/.env.example` and `docs/hosting.md`.
- `src/Crewtorch.Client`: the page at the end of a sign-in. It is part of the desktop app, so it arrives with an app update.
- `src/Crewtorch.Protocol`: the shared frame of the pages.
- Tests for the server and the client. No new dependency.
- The approved mockup is `docs/mockups/web/index.html`.
