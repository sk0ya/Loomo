# What this is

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

# Architecture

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
`IPalettePreview`, `ITerminalPeekView`, `IDetachedPaneWindow`), a factory (`Func<Window>` for the settings
windows, `GitCredentialAsk`), or for modal confirm/input the static `Dialogs.Message` /
`Dialogs.Prompt` (wired once in `RoomApp.OnStartup`, like `ToastService`). Views themselves may call `LoomoMessageBox` etc.
directly. ShellWindow's partials are code-behind, but a feature living there (Claude IDE link, local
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
