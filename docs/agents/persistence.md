# Threading and persistence (§31.15)

Keep editor operations off the UI thread: build the plan where the state is readable, run it on a writer thread
(`FileWritePlan` + `DeferredWriteQueue`, `WorkspaceRoomStore.SaveDeferred`, `TrailStore.AppendDeferred`,
`PreparedFileLoad.Prepare`). **No disk write or full-buffer copy (`VimEditorControl.Text`) on a per-keystroke
path.** A syntax language registered into the editor must implement `ILineStateSyntaxLanguage`, or every keystroke
re-tokenizes the whole file. Child-process output is read through `ChildProcessIo` (dedicated threads), never the
thread pool.

`%APPDATA%/Loomo/` holds `settings.json`, `window.json` (main window placement), `files.json` (the file list opened from the title bar, §26.10), `workspaces/`, `trail.db`, `provenance.db` (§43), `viewers/` + `viewers-state.json` (§44.2), `themes/<app|editor|terminal|preview>/` (user color themes per area, §3), `templates/` (the user's own new-file templates, §3), `lsp-servers.json`, `formatters.json`.
