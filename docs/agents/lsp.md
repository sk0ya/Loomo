# LSP, formatting, refactoring (§30, §32, §36)

Loomo owns LSP sessions, editors only hold `ILspDocument` handles. `LspServerTable` is the only extension→server
mapping (also `ILspServerAdmin` for settings and `:Lsp*` commands); `LspClientPool` runs one server per
(executable, workspace root); `LspDocumentTable` refcounts `didOpen`/`didClose`. `ILspWorkspace`/`ILspDocument`
events fire on background threads — marshal yourself. Workspace edits go through `ShellWindow.ApplyLspWorkspaceEdit`
(file operations before text edits); server-initiated `workspace/applyEdit` arrives on the LSP read thread, so the
UI must `await`, never block. Formatting is CLI-first (`FormatterRegistry`, no built-in mappings), LSP fallback.
