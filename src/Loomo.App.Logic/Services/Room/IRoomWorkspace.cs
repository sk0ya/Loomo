namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のいまのワークスペース（窓口）。切替と保存は部屋（実体は ShellWindow）が持つ。</summary>
internal interface IRoomWorkspace
{
    /// <summary>前に出ているワークスペース（未選択なら null）。</summary>
    WorkspaceSnapshot? Active { get; }

    /// <summary>ワークスペース切替の関所。切替の途中に届いた要求は <see cref="WorkspaceTransitionGate.WhenSettledAsync"/> で待つ。</summary>
    WorkspaceTransitionGate Transition { get; }

    /// <summary>いまの部屋の状態を保存する（<paramref name="immediate"/> なら間引かずに今すぐ捕まえる）。</summary>
    void Save(bool immediate = false);
}
