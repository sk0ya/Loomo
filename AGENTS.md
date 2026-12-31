# AGENTS.md

## What this is

Loomo（ルーモ, Loom × Room）is a Windows-only C# / WPF desktop app: a **room the human works in**. Panes
(Terminal / Editor / Browser / Git / Diff / Viewer / … — the authoritative list is the `PaneKind` enum in
`WorkspaceStateStore.cs`) are tiled or docked, detached into windows and restored down to caret and scroll; the
軌跡 rail (§27) records the **human's** navigation. AI work happens in Claude Code inside the terminal (§38); the
in-app AI pane (local inference agent) was removed on 2026-11-14, the IDE panes (debugger, tests, Problems list —
`Debug`/`TsIde`) on 2026-12-12 — `PaneKind.Ai`/`Trace`/`Debug`/`TsIde` stay only because the enum is persisted
numerically — and the C# IDE (`Loomo.CSharp`: Roslyn, solution explorer, NuGet, StyleCop) the same day: Roslyn is
not bundled; C# keeps only its highlighters and the external Roslyn Language Server via LSP (§33 head). Problems are still aggregated (`ShellViewModel.Problems`) for editor marks, F8 and Claude's `getDiagnostics`. Judge changes by the room chapters (§24 / §26 / §27). A large App layer (`Loomo.App` + the XAML-less `Loomo.App.*` projects) is by design.

- Solution `sk0ya.Loomo.sln`; namespaces/assemblies are `sk0ya.Loomo.*`, project folders drop the prefix.
- Design doc: `docs/設計/` (Japanese). Start at `docs/設計/README.md` (index + §→file map); §N references
  throughout the code resolve there. Chapters and many sources are 30–80KB with very long lines (XAML,
  `MarkdownPage.cs`): Grep the heading/symbol first, then Read only that range.
- Comments, commit messages and UI strings are in Japanese — match that; so are chat replies, including interim remarks and final reports.

## Commands

```powershell
dotnet build sk0ya.Loomo.sln
dotnet run --project src/Loomo.App/Loomo.App.csproj
dotnet test --filter "FullyQualifiedName~DiffUtil"
pwsh tools/dev/Test-Loomo.ps1           # everyday run (skips Category=Slow; -NoBuild to reuse the build)
pwsh tools/dev/Test-Loomo.ps1 -All      # full run, before commit
```

- `Test-Loomo.ps1` prints every failed test with its reason and appends it to a record shared across sessions. Even if a
  rerun passes, a test recorded twice or more gets fixed on the spot, not waved through as unrelated.

- Test collections run in parallel. Tests that must not overlap declare their own
  `[CollectionDefinition(..., DisableParallelization = true)]`. Never turn parallelism off globally: it doubled
  the run to 7 min. A test that reads back a store written by a `*Deferred` path must call that store's `Flush()` first.
  A test that `Show()`s a real window joins `WpfViewTests` (shared dispatcher) or `WpfWindowCollection` (own STA
  thread). Windows on parallel STA threads can crash the test host (`UCEERR_RENDERTHREADFAILURE`).
  Show it with `ShowOffscreen()`; `TestWindowCloak` hides every window the test host creates (dialogs and popups too)
  — set `LOOMO_TEST_WINDOWS_VISIBLE=1` to watch them.
- Mark tests that take seconds (a real process or node, waiting out a timeout) `[Trait("Category", "Slow")]`.

- TFM: each `*.csproj` is the source of truth (App/Tests use `-windows`). The exe is always
  `src/Loomo.App/bin/Debug/sk0ya.Loomo.App.exe` (TFM/RID not appended to the output path, on purpose).
- `Directory.Build.props` pins `RuntimeIdentifier=win-x64` for every project — without it SQLite and other
  natives for every platform land in the output. Don't remove it.
- If a running Loomo locks `bin/Debug` and breaks the build, stop that `sk0ya.Loomo.App.exe` (only the one running
  from `bin/Debug`, never the stable build) and rebuild.
- Daily-use Loomo runs from `%LOCALAPPDATA%\Loomo\stable\app\` — a fixed path; the new build waits in `stable\next\` and is copied in on handoff (`StableInstall`; made by `tools/dev/Publish-LoomoStable.ps1`),
  so it never locks `bin/Debug`. After a milestone (committed, tests green, the reported steps or new feature tried in the dev build) refresh it with the project skill
  `publish-stable` without being asked. Try the dev build in Windows Sandbox (`tools/ui/LoomoSandbox.psm1`, below); only for what the
  sandbox can't show, run it on the host with `tools/dev/Start-LoomoDev.ps1`: separate data via `LOOMO_DATA_DIR` (`%APPDATA%\Loomo-dev`). Data paths go through `LoomoDataPaths` (Core) — never hard-code
  `%APPDATA%\Loomo`; things shared by every running Loomo (`mcp-endpoint.json`, bridge, pty host) stay in `%LOCALAPPDATA%\Loomo`.
- A reported bug you can't reproduce doesn't end with questions alone: also propose a small log at the remaining suspects that
  would narrow the cause next time, and add it once agreed. It must already be on in the daily-use build (not behind an env var)
  and hold only kind, length, tab id and time — never typed text or secrets.

## UI changes — usability is part of done

Any change to a screen (pane, dialog, settings, detached window, pane-header button, context menu, viewer HTML) goes
through the project skill `ui-usability` (`.claude/skills/ui-usability/SKILL.md`): before coding a new screen, an entry
point move, or removing/hiding/merging an existing feature, write the user's step script and get agreement; build to
its rules (labels say what the thing is, state and an exit are visible, Controls.xaml styles, `Fs*` tokens, palette
keys, keyboard path); then verify before handing over — `tools/ui/Test-XamlChanges.ps1` (static), `tools/ViewHarness`
(renders a view in every theme × font size and flags clipped text, unstyled buttons, overflow, low contrast; read
every PNG), and the real app driven along the script **inside Windows Sandbox** with `tools/ui/LoomoSandbox.psm1`
(`LoomoUi.psm1` SendInput clicks/keys + screenshots run in the guest, so the human's screen and input are left alone). The same goes for
checking a bug fix in the real app. What the sandbox can't show (Claude Code link, IME, multi-monitor/DPI, GPU, LSP servers) is listed in the skill. Report what was verified and what the human still needs to look at; "未確認" alone is not a report.

## Architecture

One-way dependency **App (the box: entry exe + window) → Room (the workspace exe) → App.Logic → App domain projects → App.Parts → Services → Core**. `Loomo.Core` has no WPF: models and service interfaces. Adapters
live in `Loomo.Services` (sk0ya controls, filesystem, LSP, Git).

The App layer is several projects with the **same namespaces** (`sk0ya.Loomo.App.*`) and mirrored folders.
`Loomo.App` is **the entry and the box** (`BoxWindow`): `Program.cs` decides what to open (handoff, stable install, passing files to a running Loomo), then `BoxController` (Logic, `Services/Box/`)
starts each workspace as a **separate process** (a room), lays the rooms' windows over its own area (tabs, side by side), and waits for them. The box owns what exists once: the strip on top
(room tabs, ＋, window buttons), settings, keyboard shortcuts, the workspace list. Rooms are overlaid, never `SetParent`/owned. Box and room talk only through `BoxOps` over the relay pipe;
a room exe started directly just starts the box and exits, and rooms whose box died close (shells kept) and one of them restarts the box (`BoxRevival`): a room never shows in the taskbar on its own. The relay other programs talk to is the box's (it forwards to a room). Panes, terminals and the MCP server belong to the room process: look for Loomo by
`LoomoExecutables` (both names), and point registrations and shortcuts at `LoomoExecutables.AppPath`, never `Environment.ProcessPath`.
`Loomo.Room` (its own exe, `sk0ya.Loomo.Room.exe`, built into `Loomo.App/bin`) holds **only** XAML, its code-behind (x:Class partials, incl. the `ShellWindow.*` partials) and the
composition root (`RoomApp.xaml.cs`, `DependencyInjection/`); `AppProjectBoundaryTests` fails on any other type there.
Reason: WPF compiles a project whose XAML references its own types twice (a `*_wpftmp` temporary assembly, then the
real one), so code kept out of `Loomo.Room` compiles once. Everything else — services, ViewModels, XAML-less controls,
a dialog's result/row types — is in the XAML-less projects, none of which can see `Loomo.Room`, layered bottom-up
(the map and shared settings are `eng/AppLayer.props`): **`Loomo.App.Parts`** (the room's ground: the ports
`Services/Room/IRoom*`, tab models and workspace save state, toasts/dialogs/icons, settings and themes, Markdown,
WebView plumbing) → domains **`Inspect`** (diff, Problems) → **`Repository`** (Git, file list,
search) and **`Tools`** (editor + EditorSupport + C#, browser, terminal) → **`Loomo.App.Logic`** (the room core: Shell,
workspace, layout, trail, detach, viewers, Claude Code link, every `*Feature`, settings screens). Don't add projects
lightly: each one costs ~0.1 s on every no-op build (ten projects made no-op builds 0.8 s slower than five with no gain
per edit).
A lower project can't see a higher one, so the compiler enforces the direction; an edit recompiles only its project
(plus the ones above when its internal-or-wider shape changes). Put a type in the **lowest project that sees
everything it uses**; when domain code wants the room core (`ShellViewModel`, `RoomTabs`, layout types), go through a
port or put that code in Logic — don't pull the domain up. A model a lower layer must share (a request record, a saved
setting) is split into its own file and moved down, not referenced upward.

When Logic needs a view, don't move the code back: put the contract in Logic and let the view implement it, handed in
from the code-behind or the composition root — an interface the view implements (`ICodeOutlineView`,
`IPalettePreview`, `ITerminalPeekView`, `IDetachedPaneWindow`), a factory (`HttpRequestViewFactory`,
`Func<Window>` for the settings windows, `GitCredentialAsk`), or for modal confirm/input the static `Dialogs.Message` /
`Dialogs.Prompt` (wired once in `RoomApp.OnStartup`, like `ToastService`). Views themselves may call `LoomoMessageBox` etc.
directly. ShellWindow's partials are code-behind, but a feature living there (Claude IDE link, motion/orders, local
history, GitHub PRs, …) belongs in Logic as its own class that touches the room only through the **room ports**
(`Services/Room/IRoom*`: editors, terminals, panes, palette, diff, browser, viewers, window, status, EditorSupport,
workspace), implemented only in `ShellWindow.Room.cs` by forwarding to existing members. ShellWindow keeps a lazy
property that builds the feature and wires events; a feature that needs another feature gets it through its constructor
(or raises an event), XAML elements it drives are passed in, and XAML event handlers stay on ShellWindow as one-line
forwards. Grow a port only by what a feature needs; never pass `ShellWindow` itself, and no nested adapter class holds
it (`ShellWindowBoundaryTests`). Tab state (per-workspace sets, active tabs, list rules) is `RoomTabs`; the palette's
behaviour is `CommandPaletteController`; the key gate is `KeyboardCommandGate`. What stays in the partials by design
is the room core that coordinates views: creating/activating/closing tabs, pane layout (tiles, dock, stage, split,
detach, fullscreen), workspace switching and restore, hosting the browser and EditorSupport views, the window chrome,
the command table (palette list and key actions) and context-menu composition — each delegating its rules to Logic
controllers/policies. XAML in `Loomo.Room` reaches the XAML-less projects' types via the namespace URIs
`urn:sk0ya-loomo-app:<Services|ViewModels|Views|Converters>` (`XmlnsDefinition` in `Loomo.App.Parts/Shared/`, compiled
into every App-layer project), never `assembly=` — so moving a type between those projects doesn't touch XAML. Such
types and `x:Static` members must be **public**, since BAML can't resolve another assembly's internals. `UseReferenceAssembliesForMarkupCompile` in `Loomo.Room.csproj` hands the markup
compiler reference assemblies so a body-only edit below App doesn't recompile every XAML.
DI is wired in `src/Loomo.Room/RoomApp.xaml.cs` + `DependencyInjection/` in **two systems**: `AddLoomoShared` (Singleton: settings,
workspace catalog, bookmarks, trail — one for everything) and `AddLoomoRoom` (Scoped: folders, tabs, terminals, git, views — one
scope per workspace room). Shared must not depend on room services (scope validation + a test fail). A file shared by every running
Loomo is written only through `ExclusiveFile.Update` (read latest under a cross-process lock, apply your one change, swap), never
rewritten from memory; per-workspace files (`WorkspaceRoomStore`) are written one room at a time. Concrete services are registered as concrete
**and** interface so one instance backs both. UI is MVVM (CommunityToolkit.Mvvm), panes talk via `WeakReferenceMessenger`.

### Multi-root workspaces — ask the workspace

A workspace is a **set of folders** (`IWorkspaceService.Folders`), the most repeated defect in this codebase. Use
`workspace.Contains(path)`, `FolderFor(path)`, `FolderForOrPrimary(path)` (base to resolve against),
`ToDisplayPath(path)` — one implementation in `Loomo.Core/Files/WorkspacePaths.cs`. **Never hand-roll `StartsWith`
against a root**; use `PrimaryFolder` only when the primary specifically is meant (terminal cwd, snapshot
identity, default git target). Pass the workspace to resolvers (`FileLinkResolver.TryResolve(workspace, …)`,
`LinkOpenTargetResolver.Resolve`, `EditorSupportContext.For`) instead of choosing a base folder at the call site.
Other `RootPath`s (`WorkspaceSnapshot`, `GitService`) are different concepts.

Git, one level down (§40): don't use the ambient `GitService.RootPath` (= repo selected in the strip) to find a
path's repository. Use `GitService.Repositories.RepositoryFor(path)` and run against `git.ForPath(path)` /
`git.For(root)`. Views needing repo state read `GitWorkspaceStatus` instead of spawning `git status`; any status
must use `--no-optional-locks` (else the `.git` watcher re-fires on its own index write).

### Threading and persistence (§31.15)

Keep editor operations off the UI thread: build the plan where the state is readable, run it on a writer thread
(`FileWritePlan` + `DeferredWriteQueue`, `WorkspaceRoomStore.SaveDeferred`, `TrailStore.AppendDeferred`,
`PreparedFileLoad.Prepare`). **No disk write or full-buffer copy (`VimEditorControl.Text`) on a per-keystroke
path.** A syntax language registered into the editor must implement `ILineStateSyntaxLanguage`, or every keystroke
re-tokenizes the whole file. Child-process output is read through `ChildProcessIo` (dedicated threads), never the
thread pool.

`%APPDATA%/Loomo/` holds `settings.json`, `window.json` (main window placement), `files.json` (the file list opened from the title bar, §26.10), `workspaces/`, `trail.db`, `provenance.db` (§43), `viewers/` + `viewers-state.json` (§44.2), `motion/` (§44.3), `orders/` (§44.4; worktrees under
`%LOCALAPPDATA%/Loomo/orders/`), `themes/<app|editor|terminal|preview>/` (user color themes per area, §3), `templates/` (the user's own new-file templates, §3), `lsp-servers.json`, `formatters.json`.

### sk0ya control libraries

Terminal/Editor are the NuGet packages `sk0ya.Terminal.Controls` / `sk0ya.Editor.Controls`, but their namespaces
drop the prefix (`Terminal.Tabs.TerminalTabView`, `Editor.Controls.VimEditorControl`). Versions are pinned only in
the root `Directory.Build.props`; `-p:UseLocalEditor=true` / `-p:UseLocalTerminal=true` build against
`C:\Projects\Editor` / `C:\Projects\Terminal`. Reflecting over these assemblies from the shell tends to
hallucinate — dump the API to a file and Grep it.

- **The visible terminal is human-only.** `TerminalService.RunCommandAsync` runs in a separate
  PowerShell process. Don't type into a tab whose foreground is busy (`TerminalService.IsForegroundBusy`).
- **Persistent sessions (§34):** tabs attach to the resident `sk0ya.Loomo.Pty.Host` over a named pipe; tab id is the
  session key. `RemotePtySession.Dispose` kills the shell; a crash just drops the pipe. Both pipe ends must be
  `PipeOptions.Asynchronous` (sync handles deadlock). Terminals use the bundled ConPTY (`x64\OpenConsole.exe`) —
  anything copying the exe folder must copy subfolders too.
- Every tab's environment (Claude Code IDE integration, hook pipe, `EDITOR`) is set in `ConfigureTerminalSession`.

### LSP, formatting, refactoring (§30, §32, §36)

Loomo owns LSP sessions, editors only hold `ILspDocument` handles. `LspServerTable` is the only extension→server
mapping (also `ILspServerAdmin` for settings and `:Lsp*` commands); `LspClientPool` runs one server per
(executable, workspace root); `LspDocumentTable` refcounts `didOpen`/`didClose`. `ILspWorkspace`/`ILspDocument`
events fire on background threads — marshal yourself. Workspace edits go through `ShellWindow.ApplyLspWorkspaceEdit`
(file operations before text edits); server-initiated `workspace/applyEdit` arrives on the LSP read thread, so the
UI must `await`, never block. Formatting is CLI-first (`FormatterRegistry`, no built-in mappings), LSP fallback.

### Claude Code integration (§38)

`ClaudeIdeServer`/`ClaudeIdeTools` speak Claude Code's private VS Code protocol — tool names and result strings
(`FILE_SAVED`, `DIFF_REJECTED`, …) are theirs, don't rename. Answers go through the Dispatcher. Busy/idle comes from
the raw window title (`◐/◑` / `✳`). The hook (`sk0ya.Loomo.McpBridge.exe hook`, §45.3.1; the old PowerShell script still works) is installed into the user's global `~/.claude/settings.json`,
so it must stay a no-op outside Loomo.

`LoomoMcpServer` (§43.6 D) is a separate standard MCP server (the IDE protocol only exposes two tools to the model):
tools that **place things in front of the human** (`show_file` / `show_url` / `show_changes` / `show_diff` / `show_viewer`) plus the
read-only `viewer_guide` / `motion_guide` / `what_human_sees` / `browser_errors` (what the human is looking at; §45.5) / `grabble_notes` (the human's notes in Grabble, opened from the title bar, §26.11) / `template_guide` (the human's file templates, §3) / `terminal_output`
(what the human ran in the visible terminals, the caller's own tab left out, secrets masked; listed only when the setting is on),
plus `open_terminal` (a **new** terminal tab, not brought to the front, with at most one single-line command typed
once its first prompt appears), and nothing else — no typing into an existing terminal tab, no closing tabs, no layout changes, no
focus stealing, no file-writing tools. Loomo never writes the
user's Claude config for it; the user registers once via the palette command. Claude Code reaches it through the
stdio bridge `src/Loomo.McpBridge` (copied to `%LOCALAPPDATA%/Loomo/mcp-bridge/`), which re-reads
`mcp-endpoint.json` on every call — **don't hand the endpoint to shells via environment variables**: resident
shells (§34) predate them and outlive port changes.

### Viewers (§44.2)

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
Room features that need a view are grown as built-in viewers (`BuiltInViewers`: 動き §44.3, 言いつけ §44.4) on top of
`IViewerApiExtension` APIs (`motion`, `orders`) instead of WPF views. Standing orders run `claude -p` in a hidden worktree
and never touch the human's working tree until 採る (`cherry-pick --no-commit`, conflict forecast first); never push.

