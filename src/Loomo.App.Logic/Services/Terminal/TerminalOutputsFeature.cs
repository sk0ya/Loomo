namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ターミナルの出力を「コマンド1回分」の素材として扱う（§24.21）。OSC 133 の C〜D で切り出された出力をコマンドごとに
/// 前回・今回の2回分だけメモリに持ち、パレットから<b>前回の出力と比較する</b>（Diff のアドホック比較へ送る）／<b>エディタで開く</b>。
/// 永続化はしない（<see cref="TerminalCommandOutputs"/> の注記）。
/// </summary>
/// <param name="ownerOf">タブ ID → そのタブを持つワークスペースの ID（どこにも属さなければ <see cref="Guid.Empty"/>）。</param>
/// <param name="activeWorkspaceId">いまの部屋の ID。</param>
internal sealed class TerminalOutputsFeature(
    Func<Guid, Guid> ownerOf,
    Func<Guid?> activeWorkspaceId,
    IRoomEditors editors,
    IRoomDiff diff,
    IRoomPalette palette)
{
    private const string Category = "コマンドの出力";

    /// <summary>ワークスペースごとの置き場。裏のワークスペースのタブで終わった実行も、その持ち主へ積む。</summary>
    private readonly Dictionary<Guid, TerminalCommandOutputs> _stores = new();

    /// <summary>出力を1回分覚えた（ターミナルサポートの引き直しの合図）。</summary>
    public event Action? Recorded;

    /// <summary>いまの部屋の置き場（まだ何も無ければ null）。</summary>
    public TerminalCommandOutputs? Active
        => activeWorkspaceId() is { } active && _stores.TryGetValue(active, out var store) ? store : null;

    /// <summary>出力は D の少し後に届く（Terminal 1.0.38〜 <c>CommandOutputCaptured</c>）。ConPTY が OSC 133 の
    /// 印を本文より先に流すので、ライブラリは描画が落ち着いてから切り出す——D と同じ瞬間には揃わない。</summary>
    public void Hook(TerminalTab tab)
    {
        // 実行した場所は C の時点で覚える——出力が届くのは D の後なので、`cd` のようなコマンドでは
        // その頃にはもう移った先になっている（ペグボードの出典・§24.26）。
        string? executedIn = null;
        // その回の実行中（C〜切り出し）に届いたインライン画像（§39.10.3）。プロンプトで待っている間に届いたものは誰の
        // 出力でもないので拾わない。中身は符号化を遅らせたまま持つ（Sixel の PNG 化は見せ直しの裏のスレッドで）。
        List<TerminalInlineImage>? images = null;
        tab.View.ShellCommandActivity += (_, e) =>
        {
            if (e.Phase == ShellCommandPhase.CommandExecuted)
            {
                executedIn = tab.View.WorkingDirectory;
                images = new List<TerminalInlineImage>();
            }
        };
        tab.View.InlineImageReceived += (_, e) =>
        {
            if (images is { Count: < TerminalOutputImages.MaxImages } list)
                list.Add(new TerminalInlineImage(e.GetEncodedData, e.MimeType, e.PixelWidth, e.PixelHeight, e.Protocol, e.ReceivedUtc));
        };
        tab.View.CommandOutputCaptured += (_, e) =>
        {
            var received = images is { Count: > 0 } list ? list : null;
            images = null;
            if (RecentTerminalCommands.Normalize(e.CommandLine) is { } command)
                Record(tab.Id,
                    new TerminalCommandOutput(command, e.Output, e.ExitCode, DateTime.UtcNow, e.HeadLost,
                        tab.Id, executedIn ?? tab.View.WorkingDirectory, TerminalCommandOutput.StyledOrNull(e.StyledLines),
                        received));
        };
    }

    private void Record(Guid tabId, TerminalCommandOutput output)
    {
        var owner = ownerOf(tabId);
        if (owner == Guid.Empty)
            return;
        if (!_stores.TryGetValue(owner, out var store))
            _stores[owner] = store = new TerminalCommandOutputs();
        store.Record(output);
        Recorded?.Invoke();
    }

    /// <summary>「コマンドの出力を前回と比較」。同じコマンドを2回以上実行したものだけを新しい順に並べる。</summary>
    public void OpenComparisons()
    {
        var pairs = Active?.Pairs ?? [];
        var items = pairs.Select(pair =>
        {
            var (previous, latest) = pair;
            return new PaletteCommand(Category, RecentTerminalCommands.Title(latest.Command),
                () => Compare(previous, latest))
            {
                Badge = PairBadge(previous, latest),
                Detail = TerminalCommandOutputs.PairDetail(previous, latest),
            };
        }).ToList();
        if (items.Count == 0)
            items.Add(EmptyItem(
                "比べられる出力はまだありません",
                "同じコマンドを可視ターミナルで2回実行すると、前回と今回の出力をここから比べられます。"
                + Environment.NewLine + "出力は再起動で消えます（保存しない）。"));
        palette.ShowList(items);
    }

    /// <summary>「コマンドの出力をエディタで開く」。覚えている各コマンドの今回の出力を新しい順に並べる。</summary>
    public void OpenOutputs()
    {
        var outputs = Active?.Latest ?? [];
        var items = outputs.Select(output => new PaletteCommand(Category,
            RecentTerminalCommands.Title(output.Command), () => _ = OpenInEditorAsync(output))
        {
            Badge = RecentTerminalCommands.Badge(output.ExitCode) is { Length: > 0 } badge ? badge : null,
            Detail = TerminalCommandOutputs.OutputDetail(output),
        }).ToList();
        if (items.Count == 0)
            items.Add(EmptyItem(
                "開ける出力はまだありません",
                "可視ターミナルでコマンドを実行し終えると、その出力をここからエディタで開けます。"
                + Environment.NewLine + "出力は再起動で消えます（保存しない）。"));
        palette.ShowList(items);
    }

    /// <summary>前回と今回の出力を Diff で比べる。</summary>
    public void Compare(TerminalCommandOutput previous, TerminalCommandOutput latest)
        => diff.Show(new DiffOpenTarget.Comparison(TerminalCommandOutputs.Compare(previous, latest)));

    /// <summary>その回の出力を、読むための写しとしてエディタで開く（保存しても残さない）。</summary>
    public Task OpenInEditorAsync(TerminalCommandOutput output)
        => editors.OpenCopyAsync(TerminalCommandOutputs.DocumentName(output), output.Text);

    /// <summary>行の右端に成否の移り変わり（「✗ 1 → ✓」）。どちらも終了コード不明なら出さない。</summary>
    private static string? PairBadge(TerminalCommandOutput previous, TerminalCommandOutput latest)
    {
        var before = RecentTerminalCommands.Badge(previous.ExitCode);
        var after = RecentTerminalCommands.Badge(latest.ExitCode);
        return before.Length == 0 && after.Length == 0 ? null : $"{(before.Length == 0 ? "?" : before)} → {(after.Length == 0 ? "?" : after)}";
    }

    private static PaletteCommand EmptyItem(string title, string detail)
        => new(Category, title, () => { }) { Detail = detail };
}
