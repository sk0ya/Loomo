# Claude Code integration (§38)

`ClaudeIdeServer`/`ClaudeIdeTools` speak Claude Code's private VS Code protocol — tool names and result strings
(`FILE_SAVED`, `DIFF_REJECTED`, …) are theirs, don't rename. Answers go through the Dispatcher. Busy/idle comes from
the raw window title (`◐/◑` / `✳`). The hook (`sk0ya.Loomo.McpBridge.exe hook`, §45.3.1; the old PowerShell script still works) is installed into the user's global `~/.claude/settings.json`,
so it must stay a no-op outside Loomo.

`LoomoMcpServer` (§43.6 D) is a separate standard MCP server (the IDE protocol only exposes two tools to the model):
tools that **place things in front of the human** (`show_file` / `show_url` / `show_changes` / `show_diff` / `show_viewer`) plus the
read-only `viewer_guide` / `what_human_sees` / `browser_errors` (what the human is looking at; §45.5) / `grabble_notes` (the human's notes in the Grabble pane) / `template_guide` (the human's file templates, §3) / `terminal_output`
(what the human ran in the visible terminals, the caller's own tab left out, secrets masked; listed only when the setting is on),
plus `open_terminal` (a **new** terminal tab, not brought to the front, with at most one single-line command typed
once its first prompt appears) and `start_parallel_work` (hands one independent piece of work to a new Claude Code session in its own worktree and
new terminal tab, §38.13; listed only when the setting is on; always start it through this tool — plain `claude --worktree` branches from origin and loses unpushed commits), and nothing else — no typing into an existing terminal tab, no closing tabs, no layout changes, no
focus stealing, no file-writing tools. Loomo never writes the
user's Claude config for it; the user registers once via the palette command. Claude Code reaches it through the
stdio bridge `src/Loomo.McpBridge` (copied to `%LOCALAPPDATA%/Loomo/mcp-bridge/`), which re-reads
`mcp-endpoint.json` on every call — **don't hand the endpoint to shells via environment variables**: resident
shells (§34) predate them and outlive port changes.
