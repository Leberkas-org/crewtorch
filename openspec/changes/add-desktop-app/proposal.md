# Proposal

## Why

Players need to see at a glance who is hosting and to host, hand back or resolve a mismatch without knowing how any of it works. Until now only a test tool can do that.

## What Changes

- Add a Windows desktop app with a window and a tray icon.
- Add screens for sign-in, groups, worlds, history, members and settings.
- Add clear questions for takeover, mismatch and a wrong world in the slot.
- Add notifications.
- Add automatic updates that never interrupt hosting.

## Capabilities

### New Capabilities

- `desktop-app`: what players see and do in the app.
- `app-updates`: how the app keeps itself up to date.

### Modified Capabilities

None.

## Impact

- New project `Crewtorch.Desktop` with tests. New dependencies: Avalonia and Velopack.
- Needs `add-sync-server` and `add-dirt-town-client`.
- The AOT result from `run-feasibility-spikes` decides how the app is published.
