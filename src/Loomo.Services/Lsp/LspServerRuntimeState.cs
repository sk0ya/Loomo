using System;
using System.Collections.Generic;

namespace sk0ya.Loomo.Services.Lsp;

public enum LspServerRuntimeState
{
    Unconfigured,
    Starting,
    Initializing,
    ProjectLoading,
    Ready,
    Reconnecting,
    Stopped,
    Failed,
}

public sealed record LspServerRuntimeStatus(
    string Executable,
    string Root,
    LspServerRuntimeState State,
    string? LastError,
    int ReconnectAttempt);

/// <summary>動いている言語サーバーの様子と、起こし直し。部屋の中では <see cref="LspWorkspaceService"/> そのもの、
/// 設定画面を持つ箱（Loomo.App）では部屋への問い合わせ。</summary>
public interface ILspServerRuntime
{
    IReadOnlyList<LspServerRuntimeStatus> ServerStatuses { get; }
    event Action? ServerStateChanged;
    bool RestartServer(string executable);
}
