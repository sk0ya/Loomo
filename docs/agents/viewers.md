# Viewers (§44.2)

A viewer is a small HTML tool Claude Code writes into `%APPDATA%/Loomo/viewers/<id>/` (`viewer.json` + `index.html`); it shows
up as a tab of the Viewer pane without rebuilding Loomo. The lines are held in `ViewerRoomApi` / `ViewerTabHost` — keep them
when extending: each viewer has its own origin (`https://<id>.viewer.loomo`) and `window.loomo` exists only there; a viewer can
use only the APIs and run only the named commands its `viewer.json` declares (fixed command line; page values arrive via
`LOOMO_ARG_n` / `$LoomoInput`); the human approves that declaration once per fingerprint (stored outside the viewer folder);
commands run hidden, never in the visible terminal; nothing is written into the user's repositories. A WebView2 inside a
hidden pane never finishes initialising — load when visible, don't await it from an MCP call.
The human can also hand the Viewer pane any path or URL; `ViewerTargets.Classify` alone decides how it is shown (page /
EditorSupport / program window / browser / read-only editor / a `file-<ext>` viewer Claude made via `ViewerGenerator`, only
on request). A program's window is overlaid on the tab, never `SetParent`/owned (cross-process input queues would hang Loomo).
