# sk0ya control libraries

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
