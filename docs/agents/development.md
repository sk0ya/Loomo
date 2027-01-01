# Commands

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
  `publish-stable` without being asked. Try the dev build in Windows Sandbox (`tools/ui/LoomoSandbox.psm1`, see [UI](ui.md)); only for what the
  sandbox can't show, run it on the host with `tools/dev/Start-LoomoDev.ps1`: separate data via `LOOMO_DATA_DIR` (`%APPDATA%\Loomo-dev`). Data paths go through `LoomoDataPaths` (Core) — never hard-code
  `%APPDATA%\Loomo`; things shared by every running Loomo (`mcp-endpoint.json`, bridge, pty host) stay in `%LOCALAPPDATA%\Loomo`.
- A reported bug you can't reproduce doesn't end with questions alone: also propose a small log at the remaining suspects that
  would narrow the cause next time, and add it once agreed. It must already be on in the daily-use build (not behind an env var)
  and hold only kind, length, tab id and time — never typed text or secrets.
