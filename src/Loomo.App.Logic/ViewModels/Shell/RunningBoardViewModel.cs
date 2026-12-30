using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>一覧の行（ワークスペースの見出しか、動いているもの 1 つ）。</summary>
public abstract class RunningRow : ObservableObject
{
    /// <summary>見出しは選べない。</summary>
    public bool IsHeader => this is RunningRoomRow;
}

/// <summary>ワークスペースの見出し。</summary>
public sealed partial class RunningRoomRow(BoxRoom room) : RunningRow
{
    internal BoxRoom Room => room;
    [ObservableProperty] private string _label = room.Label;
    /// <summary>部屋が固まっていて、行が古いままかもしれない。</summary>
    [ObservableProperty] private bool _isHung;
}

/// <summary>動いているもの 1 つ。同じものは引き直しても同じインスタンスのまま値だけ変える（選択・スクロールを壊さない）。</summary>
public sealed partial class RunningItemViewModel : RunningRow
{
    internal RunningItemViewModel(BoxRoom room, RunningEntry entry)
    {
        Room = room;
        Key = entry.Key;
        Apply(entry);
    }

    internal BoxRoom Room { get; }
    public string Key { get; }
    internal RunningEntry Entry { get; private set; } = null!;

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private string _elapsed = "";
    [ObservableProperty] private RunningEntryTone _tone;
    [ObservableProperty] private bool _canStop;
    [ObservableProperty] private bool _isSnoozed;
    [ObservableProperty] private string _icon = "";

    internal void Apply(RunningEntry entry)
    {
        Entry = entry;
        Title = entry.Title;
        Detail = entry.Detail;
        Tone = entry.Tone;
        CanStop = entry.CanStop;
        IsSnoozed = entry.Group == RunningEntries.SnoozedGroup;
        Icon = entry.Kind == RunningEntryKind.Claude ? "✳" : "▶";
    }

    internal void Tick(DateTime nowUtc) => Elapsed = Entry.SinceUtc is { } since ? TerminalTabSummary.Elapsed(nowUtc - since) : "";
}

/// <summary>箱のタイトルバーの「動いているもの」（§24.54）：開いている部屋ぜんぶのぶんをワークスペースごとに並べ、
/// 選んだ行のターミナルの画面を横に映す（<see cref="Peek"/>）。中身は部屋が送ってくる（<see cref="BoxOps.Running"/>）。</summary>
/// <param name="rooms">帯のタブの並び。</param>
/// <param name="select">その部屋を前に出す。</param>
public sealed partial class RunningBoardViewModel(IReadOnlyList<BoxRoom> rooms, Action<BoxRoom> select) : ObservableObject
{
    public ObservableCollection<RunningRow> Rows { get; } = [];

    /// <summary>画面を映している行。</summary>
    [ObservableProperty] private RunningRow? _selected;
    /// <summary>選んだ行のターミナルの画面。行が消えても（コマンドが終わっても）結果を読めるよう、選び直すまで残す。</summary>
    [ObservableProperty] private TerminalPeekViewModel? _peek;
    /// <summary>動いているものの数（「あとで」は除く）。</summary>
    [ObservableProperty] private int _count;
    /// <summary>人の番の数（タブの印の合計）。</summary>
    [ObservableProperty] private int _attention;
    [ObservableProperty] private string _spokenName = "動いているもの";
    [ObservableProperty] private bool _isEmpty = true;

    private bool _isOpen;

    private IEnumerable<RunningItemViewModel> Items => Rows.OfType<RunningItemViewModel>();

    partial void OnPeekChanged(TerminalPeekViewModel? oldValue, TerminalPeekViewModel? newValue) => oldValue?.Dispose();

    partial void OnSelectedChanged(RunningRow? value)
    {
        if (!_isOpen || value is not RunningItemViewModel item || RunningFeature.TerminalTabIdOf(item.Key) is not { } tab || Peek?.TabId == tab)
            return;
        var room = item.Room;
        Peek = new TerminalPeekViewModel(tab, item.Title,
            fetch: async () => await room.AskAsync(BoxOps.Peek, tab.ToString()) is { } reply ? reply.Payload : "このワークスペースは応答していません。",
            send: async text => await room.AskAsync(BoxOps.PeekSend, BoxOps.Write(new PeekInput(tab, text))) is { Ok: true });
        _ = Peek.StartAsync();
    }

    /// <summary>見せ始める。先に、人の番のもの・いま見ている部屋のものを選んでおく。</summary>
    public void Open()
    {
        _isOpen = true;
        Refresh();
        Tick();
    }

    public void Close()
    {
        _isOpen = false;
        Selected = null;
        Peek = null;
    }

    /// <summary>部屋の並び・名前・動いているものが変わった。</summary>
    public void Refresh()
    {
        var now = DateTime.UtcNow;
        var headers = Rows.OfType<RunningRoomRow>().ToDictionary(r => r.Room);
        var items = Items.ToDictionary(i => (i.Room, i.Key));
        var wanted = new List<RunningRow>();
        foreach (var room in rooms.Where(r => r.Running.Count > 0))
        {
            var header = headers.GetValueOrDefault(room) ?? new RunningRoomRow(room);
            header.Label = room.Label;
            wanted.Add(header);
            foreach (var entry in room.Running)
            {
                if (items.TryGetValue((room, entry.Key), out var item))
                    item.Apply(entry);
                else
                    item = new RunningItemViewModel(room, entry);
                item.Tick(now);
                wanted.Add(item);
            }
        }

        var selected = Selected;
        foreach (var gone in Rows.Except(wanted).ToList())
            Rows.Remove(gone);
        for (var i = 0; i < wanted.Count; i++)
        {
            var index = Rows.IndexOf(wanted[i]);
            if (index < 0)
                Rows.Insert(i, wanted[i]);
            else if (index != i)
                Rows.Move(index, i);
        }
        // 並べ替えで ListBox が選択を落とすことがあるので、残っている行なら選び直す。
        Selected = selected is not null && Rows.Contains(selected) ? selected : null;

        Count = Items.Count(i => !i.IsSnoozed);
        Attention = rooms.Sum(r => r.Attention);
        SpokenName = Attention > 0 ? $"動いているもの {Count} 件、あなたの番 {Attention} 件" : Count > 0 ? $"動いているもの {Count} 件" : "動いているもの";
        IsEmpty = Rows.Count == 0;
        if (_isOpen && Peek is null)
            Selected = Items.FirstOrDefault(i => i.Tone == RunningEntryTone.Attention)
                ?? Items.FirstOrDefault(i => i.Room.IsActive) ?? Items.FirstOrDefault();
    }

    /// <summary>見せている間、経過と応答の有無を進める。</summary>
    public void Tick()
    {
        var now = DateTime.UtcNow;
        foreach (var item in Items)
            item.Tick(now);
        foreach (var header in Rows.OfType<RunningRoomRow>())
            header.IsHung = header.Room.Window != IntPtr.Zero && BoxNative.IsHungAppWindow(header.Room.Window);
    }

    /// <summary>その部屋のそのタブへ行く。</summary>
    public void Go(RunningItemViewModel item)
    {
        select(item.Room);
        Do(item, RunningOrder.Go);
    }

    public void Stop(RunningItemViewModel item) => Do(item, RunningOrder.Stop);
    public void Snooze(RunningItemViewModel item) => Do(item, item.IsSnoozed ? RunningOrder.Unsnooze : RunningOrder.Snooze);

    private static void Do(RunningItemViewModel item, string action)
        => item.Room.Tell(BoxOps.RunningDo, BoxOps.Write(new RunningOrder(action, item.Key)));
}
