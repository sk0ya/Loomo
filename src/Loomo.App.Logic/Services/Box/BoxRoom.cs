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

    /// <summary>人の番の数。無ければ 0。</summary>
    [ObservableProperty] private int _attention;
    /// <summary>作業中の印を出すか。人の番があれば、そちらだけを出す。</summary>
    [ObservableProperty] private bool _showsWorking;
    /// <summary>読み上げの名前（名前と、印の意味）。</summary>
    [ObservableProperty] private string _spokenName = "";

    /// <summary>名前と印を部屋の報告に合わせる。</summary>
    internal void Describe(string label)
    {
        Label = label;
        Attention = HasEnded ? 0 : Report.Attention;
        ShowsWorking = !HasEnded && Report.IsWorking && Attention == 0;
        var state = Attention > 0 ? $"あなたの番 {Attention} 件" : ShowsWorking ? "Claude Code が作業中" : null;
        SpokenName = state is null ? label : $"{label}、{state}";
        ToolTip = (Folder, state) switch
        {
            (null, _) => state,
            (_, null) => Folder,
            _ => $"{Folder}{Environment.NewLine}{state}",
        };
    }

    /// <summary>開いた（開いている）ワークスペースのプライマリフォルダー。まだ無ければ null。</summary>
    internal string? Folder { get; set; }
    internal Process? Process { get; set; }
    internal IntPtr Window { get; set; }
    internal RoomReport Report { get; set; } = new();
    /// <summary>この部屋で動いているもの（部屋が送ってきたまま）。</summary>
    internal IReadOnlyList<RunningEntry> Running { get; set; } = [];
    internal DateTime LastActiveUtc { get; set; }
    /// <summary>部屋の窓が画面に出ているか（箱が出した・隠した記録）。</summary>
    internal bool Visible { get; set; }
    /// <summary>もう映さないが、新しい部屋が描き終えるまで手前に残してある（<c>BoxController.Swap</c>）。</summary>
    internal bool Leaving { get; set; }
    /// <summary>出したばかりで、まだ描き終えていない。</summary>
    internal bool Drawing { get; set; }
    /// <summary>ペインの全画面（F11）の間。箱は位置も重なりも触らない。</summary>
    internal bool Fullscreen { get; set; }
    /// <summary>選ばれないまま裏で起きた部屋。支度の途中で自分に焦点を当てて前面へ出てくることがあり、それを「選んだ」と受け取らない。</summary>
    internal bool Quiet { get; set; }
    internal bool Closing { get; set; }
    /// <summary>閉じたあと部屋が 1 つも残らなければ、窓を閉じずに開始画面へ戻る（タブの × から閉じた）。</summary>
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

    internal Task<InstanceRelay.Reply?> AskAsync(string op, string? payload = null, TimeSpan? wait = null)
        => Process is null || HasEnded ? Task.FromResult<InstanceRelay.Reply?>(null)
            : InstanceRelay.SendAsync(InstanceRelay.PipeName(ProcessId), new InstanceRelay.Message(op, Payload: payload), wait ?? TimeSpan.FromSeconds(4));

    internal void Tell(string op, string? payload = null) => _ = AskAsync(op, payload);
}
