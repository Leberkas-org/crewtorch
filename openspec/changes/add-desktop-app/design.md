# Design

## Context

All sync work already exists in `Crewtorch.Client`. The app shows its state and sends it commands.

## Goals / Non-Goals

**Goals:**
- No sync decisions in the user interface.
- Layout and texts approved by the owner before they are built.

**Non-Goals:**
- Linux and Steam Deck packages, a Join button, themes, a web page.

## Decisions

- **Mockup first.** A clickable HTML mockup of all screens and questions is approved before any Avalonia work, because changing it then is cheap.
- **View models** receive immutable snapshots from the client actors through one bridge that switches to the UI thread. Actors never see view models.
- **Compiled bindings** everywhere, because reflection bindings do not work with AOT.
- **Velopack** starts as the very first thing in `Main`. The feed is GitHub Releases. The client asks one gate, `IUpdateGate.CanRestart`, which is false during a session or transfer.
- **One instance.** A second start brings up the existing window, so two apps never work on the same files.
- **Token storage:** Windows DPAPI for the current user.
- **Texts** in resource files for English and German. A test fails when a key is missing in one of them.
- **Tests:** view models directly, main screens with Avalonia's headless tests.

## Risks / Trade-offs

- [Players do not understand push and pull] → The buttons say what happens, such as "Use my version", and the owner's crew tries the mockup.
- [The unsigned installer triggers a Windows warning] → The download page explains it. Signing can come later.
- [AOT fails for the full app] → It is published self-contained without AOT.
