using CommunityToolkit.Mvvm.ComponentModel;

namespace sk0ya.Loomo.App.Services;

/// <summary>箱の中の部屋 1 つ（帯のタブ 1 つ）。部屋のプロセスが終わっても、閉じるか開き直すまで残る。</summary>
public sealed partial class BoxRoom : ObservableObject
{
    /// <summary>帯に出す名前。</summary>
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private string? _toolTip;
    /// <summary>いま操作している部屋か。</summary>
    [ObservableProperty] private bool _isActive;
    /// <summary>左右に並べた組の片方か。</summary>
    [ObservableProperty] private bool _isPaired;
    /// <summary>部屋のプロセスが、閉じていないのに終わった。</summary>
    [ObservableProperty] private bool _hasEnded;
    /// <summary>タブに × を出すか（最後の 1 つが何も開いていなければ出さない）。</summary>
    [ObservableProperty] private bool _canClose;

    /// <summary>開いた（開いている）ワークスペースのプライマリフォルダー。まだ無ければ null。</summary>
    internal string? Folder { get; set; }
    internal Process? Process { get; set; }
    internal IntPtr Window { get; set; }
    internal RoomReport Report { get; set; } = new();
    internal DateTime LastActiveUtc { get; set; }
    /// <summary>部屋の窓が画面に出ているか（箱が出した・隠した記録）。</summary>
    internal bool Visible { get; set; }
    /// <summary>ペインの全画面（F11）の間。箱は位置も重なりも触らない。</summary>
    internal bool Fullscreen { get; set; }
    /// <summary>選ばれないまま裏で起きた部屋。支度の途中で自分に焦点を当てて前面へ出てくることがあり、それを「選んだ」と受け取らない。</summary>
    internal bool Quiet { get; set; }
    internal bool Closing { get; set; }
    /// <summary>閉じたあと部屋が 1 つも残らなければ、窓を閉じずに空の部屋を開く（タブの × から閉じた）。</summary>
    internal bool LeavesEmpty { get; set; }
    internal bool Spanned { get; set; }
    /// <summary>画面から見えないよう覆わせた（別の仮想デスクトップにいる・タスクビューが出ている）。</summary>
    internal bool Veiled { get; set; }
    /// <summary>覆う・戻すを頼んでいる途中。</summary>
    internal bool Veiling { get; set; }
    internal Guid[] SentOthers { get; set; } = [];

    internal int ProcessId => Process?.Id ?? 0;
    /// <summary>窓を出して報告を済ませ、動いている。</summary>
    internal bool IsUp => Window != IntPtr.Zero && !HasEnded;

    internal Task<InstanceRelay.Reply?> AskAsync(string op, string? payload = null)
        => Process is null || HasEnded ? Task.FromResult<InstanceRelay.Reply?>(null)
            : InstanceRelay.SendAsync(InstanceRelay.PipeName(ProcessId), new InstanceRelay.Message(op, Payload: payload), TimeSpan.FromSeconds(4));

    internal void Tell(string op, string? payload = null) => _ = AskAsync(op, payload);
}
