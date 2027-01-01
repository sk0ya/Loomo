# Multi-root workspaces — ask the workspace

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
