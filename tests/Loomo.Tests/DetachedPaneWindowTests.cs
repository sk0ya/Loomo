using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using sk0ya.Loomo.App.Detach;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>切り離しウィンドウの項目ホスティング（アクティブ切替・可視制御・破棄）の固定。UI 型を扱うため STA。</summary>
[Collection(WpfWindowCollection.Name)]
public class DetachedPaneWindowTests
{
    [Fact]
    public void 最大化解除ドラッグでは掴んだ横位置の比率を維持する()
    {
        var position = DetachedPaneWindow.CalculateRestoredTopLeft(
            cursor: new Point(1200, 20),
            captionPoint: new Point(960, 12),
            maximizedWidth: 1920,
            restoredBounds: new Rect(100, 100, 1000, 700));

        Assert.Equal(new Point(700, 8), position);
    }

    [Fact]
    public void 最大化解除ドラッグの横位置比率はウィンドウ内に制限する()
    {
        var position = DetachedPaneWindow.CalculateRestoredTopLeft(
            cursor: new Point(1200, 20),
            captionPoint: new Point(2500, 12),
            maximizedWidth: 1920,
            restoredBounds: new Rect(100, 100, 1000, 700));

        Assert.Equal(new Point(200, 8), position);
    }

    // タブ3枚：A[0..160] B[160..310] C[310..430]（中心 80 / 235 / 370）。
    private static readonly double[] Centers = { 80.0, 235.0, 370.0 };

    [Fact]
    public void 右へ運んだタブは右端が隣の中心を越えたところで入れ替わる()
    {
        // A(幅160)を掴んで右へ。右端が B の中心(235)を越える＝左端 75 を過ぎたら B と入れ替わる。
        Assert.Equal(0, DetachedPaneWindow.CalculateReorderIndex(Centers, 0, draggedLeft: 70, draggedRight: 230));
        Assert.Equal(1, DetachedPaneWindow.CalculateReorderIndex(Centers, 0, draggedLeft: 80, draggedRight: 240));
        Assert.Equal(2, DetachedPaneWindow.CalculateReorderIndex(Centers, 0, draggedLeft: 220, draggedRight: 380));
    }

    [Fact]
    public void 左へ運んだタブは左端が手前の中心を越えたところで入れ替わる()
    {
        Assert.Equal(2, DetachedPaneWindow.CalculateReorderIndex(Centers, 2, draggedLeft: 240, draggedRight: 360));
        Assert.Equal(1, DetachedPaneWindow.CalculateReorderIndex(Centers, 2, draggedLeft: 230, draggedRight: 350));
        Assert.Equal(0, DetachedPaneWindow.CalculateReorderIndex(Centers, 2, draggedLeft: 70, draggedRight: 190));
    }

    [Fact]
    public void 幅の広いタブでも末尾へ届く()
    {
        // 中心どうしで比べていたときの取りこぼし：掴んだタブ(幅160)は帯の内側へクランプされるので、
        // 隣(幅150)より広いと中心が隣の中心を越えられず、右端まで運んでも末尾へ行けなかった。
        var centers = new[] { 80.0, 235.0 };   // A[0..160] B[160..310]、クランプ後の A の左端は最大 150

        Assert.Equal(1, DetachedPaneWindow.CalculateReorderIndex(centers, 0, draggedLeft: 150, draggedRight: 310));
    }

    [Fact]
    public void 入れ替えの境目は左右どちらへ運んでも同じで行き来しても暴れない()
    {
        // A を右へ運んで B と入れ替えた直後（A は index 1・左端 76）、そのまま押し戻さない限り戻らない。
        var afterSwap = new[] { 75.0, 230.0 };   // B[0..150] A[150..310]

        Assert.Equal(1, DetachedPaneWindow.CalculateReorderIndex(afterSwap, 1, draggedLeft: 76, draggedRight: 236));
        Assert.Equal(0, DetachedPaneWindow.CalculateReorderIndex(afterSwap, 1, draggedLeft: 74, draggedRight: 234));
    }

    [Fact]
    public void コンテナ未生成のタブは並べ替えの判定から外す()
    {
        // 中心が取れないタブ（NaN）は境目に数えない＝掴んだタブが勝手に飛ばない。
        var centers = new[] { 80.0, double.NaN, 370.0 };

        Assert.Equal(0, DetachedPaneWindow.CalculateReorderIndex(centers, 0, draggedLeft: 70, draggedRight: 230));
        Assert.Equal(-1, DetachedPaneWindow.CalculateReorderIndex(centers, 5, draggedLeft: 70, draggedRight: 230));
    }

    [Fact]
    public void ドラッグ中の案内は離したときに起きることを出す()
    {
        Assert.Equal("離すと新しいウィンドウ", TabDragGhost.HintFor(DragDropEffects.None));
        Assert.Equal("このタブ帯へ入れる", TabDragGhost.HintFor(DragDropEffects.Move));

        // 1枚だけの切り離し窓から引き出しても分かれない（EndDrag が弾く）ので、起きないことを約束しない。
        Assert.Equal("すでに単独のウィンドウ", TabDragGhost.HintFor(DragDropEffects.None, canSplit: false));
        Assert.Equal("このタブ帯へ入れる", TabDragGhost.HintFor(DragDropEffects.Move, canSplit: false));
    }

    [Fact]
    public void ドラッグ中の案内は窓の上なら帯の外でもタブになると出す()
    {
        // タブ帯（34px）を外しても切り離しウィンドウの上なら、離せばその窓のタブになる。
        Assert.Equal("このウィンドウのタブにする",
            TabDragGhost.HintFor(DragDropEffects.None, canSplit: true, overMergeTarget: true));
        // 帯の上（受け手が Move を返している）ならそちらの案内を優先する。
        Assert.Equal("このタブ帯へ入れる",
            TabDragGhost.HintFor(DragDropEffects.Move, canSplit: true, overMergeTarget: true));
        // 1枚だけの窓から引き出しても、相手の窓の上なら結合はできる。
        Assert.Equal("このウィンドウのタブにする",
            TabDragGhost.HintFor(DragDropEffects.None, canSplit: false, overMergeTarget: true));
    }

    [Fact]
    public void 切り離しウィンドウが出ていれば次の項目はそのタブになる()
    {
        RunSta(() =>
        {
            var owner = new Window { Width = 200, Height = 200, ShowInTaskbar = false };
            owner.ShowOffscreen();                       // Owner に指定するには表示済みである必要がある
            var manager = NewManager(owner);
            try
            {
                var first = NewItem("A");
                manager.Detach(first);          // 窓が1つも無いので新しい窓が開く

                var second = NewItem("B");
                manager.Detach(second);         // 窓が出ているので同じ入口でもタブとして足される

                // 窓は増えず、2枚目はタブとして足されてアクティブになる。
                Assert.Equal(new[] { first, second }, manager.AllItems);
                Assert.True(second.IsActive);
                Assert.False(first.IsActive);
            }
            finally
            {
                manager.CloseAll();
                owner.Close();
            }
        });
    }

    [Fact]
    public void 常に手前は保存され_復元で戻る()
    {
        RunSta(() =>
        {
            var owner = new Window { Width = 200, Height = 200, ShowInTaskbar = false };
            owner.ShowOffscreen();
            var manager = NewManager(owner);
            try
            {
                manager.Detach(NewItem("A"));
                var window = Assert.Single(manager.Windows);
                window.SetTopmost(true);

                var snapshots = manager.Capture(item => new sk0ya.Loomo.App.Services.DetachedItemSnapshot { Kind = "Editor", Text = item.Title });
                Assert.True(Assert.Single(snapshots).IsTopmost);

                manager.Restore(snapshots, s => NewItem(s.Text ?? ""));
                var restored = Assert.Single(manager.Windows);
                Assert.True(restored.Window.Topmost);
            }
            finally
            {
                manager.CloseAll();
                owner.Close();
            }
        });
    }

    [Fact]
    public void 切り離した窓は本体を_Owner_に持たない()
    {
        // Owner だと本体より常に手前に居座り、本体へ渡した操作（差分の札から「Git 一覧で表示」）の行き先が
        // 窓の下に隠れて、押しても何も起きないように見えた。手前に置き続けるのはピン（Topmost）の役目。
        RunSta(() =>
        {
            var owner = new Window { Width = 200, Height = 200, ShowInTaskbar = false };
            owner.ShowOffscreen();
            var manager = NewManager(owner);
            try
            {
                manager.Detach(NewItem("A"));
                var window = Assert.Single(manager.Windows);
                Assert.Null(window.Window.Owner);
                Assert.Empty(owner.OwnedWindows);
            }
            finally
            {
                manager.CloseAll();
                owner.Close();
            }
        });
    }

    [Fact]
    public void 中身はリサイズ枠と重ならない()
    {
        // 枠の上の押下は非クライアント（サイズ変更）扱いで WPF へ届かない。中身を縁まで敷くと、縁に貼り付く
        // エディタのスクロールバー（幅 6px＝枠と同じ）が見えているのに掴めなかった（左右並び差分の右エディタ）。
        RunSta(() =>
        {
            var window = new DetachedPaneWindow(NewManager(new Window()));
            var border = System.Windows.Shell.WindowChrome.GetWindowChrome(window).ResizeBorderThickness;
            var host = (Grid)window.FindName("ContentHost");

            Assert.True(border.Right > 0);
            Assert.Equal(new Thickness(border.Left, 0, border.Right, border.Bottom), host.Margin);
        });
    }

    [Fact]
    public void 戻せるタブはメインの帯へ返せる()
    {
        RunSta(() =>
        {
            var manager = NewManager(new Window());
            var window = new DetachedPaneWindow(manager);
            var returned = 0;
            var keep = NewItem("keep");                       // 窓が空になって閉じないよう1枚残す
            var item = new DetachedItem(
                DetachKind.EditorMove, "A", new Border(), icon: null, dispose: () => Assert.Fail("戻すときは破棄しない"))
            {
                Return = new DetachReturn(TabEntryKind.Editor, () => returned++),
            };
            window.AddItem(keep);
            window.AddItem(item);

            manager.BeginDrag(item, window);
            Assert.Equal(TabEntryKind.Editor, manager.DraggingReturn?.Kind);

            manager.ReturnDraggedToMain();

            Assert.Equal(1, returned);
            Assert.False(window.Contains(item));   // 窓からは外れ、実体はメイン側で生き続ける
            Assert.True(window.Contains(keep));
            manager.ClearDrag();
        });
    }

    [Fact]
    public void 右クリックからメインウィンドウへ戻せる()
    {
        RunSta(() =>
        {
            var window = new DetachedPaneWindow(NewManager(new Window()));
            var returned = 0;
            var keep = NewItem("Diff");                       // 戻り先を持たない＝戻す項目を出さない
            var item = new DetachedItem(
                DetachKind.TerminalMove, "pwsh", new Border(), icon: null, dispose: () => Assert.Fail("戻すときは破棄しない"))
            {
                Return = new DetachReturn(TabEntryKind.Terminal, () => returned++),
            };
            window.AddItem(keep);
            window.AddItem(item);

            Assert.DoesNotContain("メインウィンドウへ戻す", Headers(window.BuildTabMenu(keep)));
            var entry = window.BuildTabMenu(item).Items.OfType<MenuItem>().First();
            Assert.Equal("メインウィンドウへ戻す", entry.Header);
            entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.Equal(1, returned);
            Assert.False(window.Contains(item));
            Assert.True(window.Contains(keep));
        });
    }

    [Fact]
    public void 種類の違うタブも一つの並びに並び_閉じるとその区画だけ畳み_保存した分け方が戻る()
    {
        RunSta(() =>
        {
            var manager = NewManager(new Window());
            var window = new DetachedPaneWindow(manager);
            var editor = NewItem("a.cs");
            var terminal = new DetachedItem(DetachKind.TerminalMove, "pwsh", new Border());
            var diff = new DetachedItem(DetachKind.EditorMirror, "差分", new Border());
            foreach (var item in new[] { editor, terminal, diff })
                window.AddItem(item);
            Assert.Equal(1, Shown());

            Tile(window, [editor, terminal, diff]);
            Assert.Equal(3, Shown());
            Assert.True(editor.IsActive);   // 1 番のタブが選ばれる

            var saved = window.Capture(item => new DetachedItemSnapshot { Kind = item.Kind.ToString() });
            Assert.NotNull(saved.TileLayout);

            window.RemoveItem(terminal, dispose: true);
            Assert.Equal(2, Shown());
            Assert.True(editor.IsActive);

            var restored = new List<DetachedItem>();
            manager.Restore([saved], _ => { var item = NewItem("戻した"); restored.Add(item); return item; });
            Assert.Equal(saved.Items.Select(item => item.Id), restored.Select(item => item.Id));
            Assert.All(restored, item => Assert.Equal(Visibility.Visible, item.Content.Visibility));
            manager.CloseAll();

            int Shown() => new[] { editor, terminal, diff }.Count(item => item.Content.Visibility == Visibility.Visible && item.Content.Parent is not null);
        });
    }

    [Fact]
    public void 並べていないタブを選ぶとそのタブだけが映り_並べたタブを選ぶと並びが戻る()
    {
        RunSta(() =>
        {
            var window = NewWindow();
            var items = new[] { NewItem("1"), NewItem("2"), NewItem("3") };
            foreach (var item in items)
                window.AddItem(item);
            Tile(window, [items[0], items[1]]);

            window.SetActive(items[2]);

            Assert.Equal([Visibility.Collapsed, Visibility.Collapsed, Visibility.Visible], items.Select(item => item.Content.Visibility));
            Assert.DoesNotContain("タイル表示をやめる", Headers(window.BuildTabMenu(items[2])));
            Assert.Contains("タイル表示をやめる", Headers(window.BuildTabMenu(items[0])));

            window.SetActive(items[1]);

            Assert.Equal([Visibility.Visible, Visibility.Visible, Visibility.Collapsed], items.Select(item => item.Content.Visibility));
            window.BuildTabMenu(items[1]).Items.OfType<MenuItem>().Single(entry => (string)entry.Header == "タイル表示をやめる")
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal([Visibility.Collapsed, Visibility.Visible, Visibility.Collapsed], items.Select(item => item.Content.Visibility));
        });
    }

    [Fact]
    public void 五枚以上なら選ぶまで並べられず_選んだ分だけを相手にする()
    {
        RunSta(() =>
        {
            var window = NewWindow();
            var items = Enumerable.Range(1, 5).Select(n => NewItem(n.ToString())).ToList();
            foreach (var item in items)
                window.AddItem(item);

            var entry = TileEntry();
            Assert.False(entry.IsEnabled);
            Assert.Equal("タイル表示（Ctrl＋クリックで 4 個まで選ぶ）", entry.Header);

            window.SelectTab(items[0], range: false);   // 見ている 5 枚目と一緒に選ばれる
            Assert.Equal(["1", "5"], items.Where(item => item.IsSelected).Select(item => item.Title));
            Assert.True(TileEntry().IsEnabled);

            window.SelectTab(items[0], range: true);    // 5 枚目からここまで
            Assert.False(TileEntry().IsEnabled);
            Assert.Equal("タイル表示（4 個まで）", TileEntry().Header);

            MenuItem TileEntry() => window.BuildTabMenu(items[0]).Items.OfType<MenuItem>().Single(it => ((string)it.Header).StartsWith("タイル表示"));
        });
    }

    private static void Tile(DetachedPaneWindow window, IReadOnlyList<DetachedItem> items)
    {
        var tabs = items.Select(item => new TabTileTab(item.Id, PaneKind.Editor, item.Title)).ToList();
        ((ITabTileRoomView)window).Apply(TabTilePlan.Choices(tabs)[0], tabs);
    }

    private static IEnumerable<object?> Headers(ContextMenu menu) => menu.Items.OfType<MenuItem>().Select(entry => entry.Header);

    [Fact]
    public void 窓だけが無くなるときは移したターミナルを終わらせず_人が閉じたときだけ終わらせる()
    {
        RunSta(() =>
        {
            int closed = 0, suspended = 0;
            DetachedItem Terminal() => new(DetachKind.TerminalMove, "pwsh", new Border(), icon: null, dispose: () => closed++)
            {
                Suspend = () => suspended++,
            };
            var window = new DetachedPaneWindow(NewManager(new Window()));
            window.AddItem(Terminal());
            window.CloseAndDisposeItems();       // ワークスペースの切り替え・Loomo の終了
            Assert.Equal((0, 1), (closed, suspended));

            window = new DetachedPaneWindow(NewManager(new Window()));
            window.AddItem(NewItem("keep"));
            var item = Terminal();
            window.AddItem(item);
            window.RemoveItem(item, dispose: true);   // タブの ×
            Assert.Equal((1, 1), (closed, suspended));
        });
    }

    [Fact]
    public void 最大化で覚えた窓も焦点を奪わずに出せ_動かさなければ最大化のまま覚える()
    {
        // WPF の Show は「ShowActivated=false かつ最大化」を例外で断る。Claude の show_diff が開けなくなっていた（2026-12-28）。
        RunSta(() =>
        {
            var bounds = new ScreenRect(-20000, -20000, -19200, -19400);
            var window = new DetachedPaneWindow(NewManager(new Window())) { ShowActivated = false };
            window.PlaceAtStartup(new ShellWindowPlacement(bounds, ShellWindowShape.Maximized));
            window.Show();

            Assert.True(window.IsVisible);
            Assert.Equal(WindowState.Normal, window.WindowState);
            Assert.Equal(ShellWindowShape.Maximized, window.CapturePlacement()!.Shape);

            window.Left += 50;   // 人が動かしたら、いまの形で覚える
            Assert.Equal(ShellWindowShape.Normal, window.CapturePlacement()!.Shape);
            window.Close();
        });
    }

    [Fact]
    public void Escでやめたドラッグはタブを動かさない()
    {
        RunSta(() =>
        {
            var manager = NewManager(new Window());
            var window = new DetachedPaneWindow(manager);
            var keep = NewItem("keep");
            var item = NewItem("A");
            window.AddItem(keep);
            window.AddItem(item);

            manager.BeginDrag(item, window);
            manager.CancelDrag();
            manager.EndDrag(DragDropEffects.None);   // 離した場所で結合も分離もしない

            Assert.True(window.Contains(item));
            Assert.Equal(2, window.ItemCount);
            manager.ClearDrag();
        });
    }

    [Fact]
    public void 戻し先を持たないタブは帯に受けさせない()
    {
        RunSta(() =>
        {
            var manager = NewManager(new Window());
            var window = new DetachedPaneWindow(manager);
            var keep = NewItem("keep");
            var item = NewItem("Diff");            // Return なし＝Diff やプレビューの複製
            window.AddItem(keep);
            window.AddItem(item);

            manager.BeginDrag(item, window);

            Assert.Null(manager.DraggingReturn);   // メインの帯は受け口を出さない
            manager.ReturnDraggedToMain();
            Assert.True(window.Contains(item));    // 呼ばれても何も起きない
            manager.ClearDrag();
        });
    }

    [Fact]
    public void 追加した項目はアクティブになり他は退避する()
    {
        RunSta(() =>
        {
            var window = NewWindow();
            var a = NewItem("A");
            var b = NewItem("B");

            window.AddItem(a);
            window.AddItem(b);

            Assert.Equal(2, window.ItemCount);
            Assert.False(a.IsActive);
            Assert.True(b.IsActive);
            Assert.Equal(Visibility.Collapsed, a.Content.Visibility);
            Assert.Equal(Visibility.Visible, b.Content.Visibility);

            window.SetActive(a);
            Assert.True(a.IsActive);
            Assert.False(b.IsActive);
            Assert.Equal(Visibility.Visible, a.Content.Visibility);
            Assert.Equal(Visibility.Collapsed, b.Content.Visibility);
        });
    }

    [Fact]
    public void 非アクティブ項目を破棄付きで外すと破棄されアクティブは保たれる()
    {
        RunSta(() =>
        {
            var window = NewWindow();
            var disposed = 0;
            var a = NewItem("A");
            var b = NewItem("B", dispose: () => disposed++);

            window.AddItem(a);
            window.AddItem(b);
            window.SetActive(a);       // A をアクティブに（B は非アクティブ）

            window.RemoveItem(b, dispose: true);

            Assert.Equal(1, disposed);
            Assert.Equal(1, window.ItemCount);
            Assert.True(a.IsActive);   // 非アクティブ側を外したのでアクティブは動かない
        });
    }

    [Fact]
    public void 移動用に破棄なしで外すと破棄されない()
    {
        RunSta(() =>
        {
            var window = NewWindow();
            var disposed = 0;
            var a = NewItem("A");
            var b = NewItem("B", dispose: () => disposed++);
            window.AddItem(a);
            window.AddItem(b);

            window.RemoveItem(b, dispose: false);

            Assert.Equal(0, disposed);
            Assert.Equal(1, window.ItemCount);
            Assert.False(window.Contains(b));
        });
    }

    /// <summary>器を作り直すときの行き先は「実体から読めた最後の URL」。実体の生成には1秒ほどかかり、
    /// その最中に次の作り直しが走ると URL は読めない——そこで切り離したときの URL へ落とすと、
    /// それ以降に見ていたページが黙って捨てられる（窓を続けて2度またいだときに出る）。</summary>
    [Fact]
    public void 切り離しブラウザの行き先はURLを読めない間も最後に見えたページを保つ()
    {
        var address = new SpinoffBrowserAddress("https://example.com/start");
        Assert.Equal("https://example.com/start", address.Value);

        address.Note("https://example.com/page2");
        Assert.Equal("https://example.com/page2", address.Value);

        // 生成中・落ちた後は実体から読めない（null／空）。行き先の消失として扱わない。
        address.Note(null);
        address.Note("");
        address.Note("   ");
        Assert.Equal("https://example.com/page2", address.Value);

        // ラッパーの Source では取り残される data: の遷移も、正本から控えれば残る。
        address.Note("data:text/html,%3Cp%3Ehi%3C/p%3E");
        Assert.Equal("data:text/html,%3Cp%3Ehi%3C/p%3E", address.Value);
    }

    [Fact]
    public void 窓をまたいで移した器は作り直される()
    {
        RunSta(() =>
        {
            // WebView2（コンポジション版）は再ペアレントすると元の窓のコンポジタに残って空表示になるので、
            // 器は載せ替えのたびに中身を作り直す。実機では窓をまたいで移したブラウザのタブが真っ白だった。
            // 「外す・足す」は同じディスパッチャパスで済むが、移動先が別ウィンドウなら Unloaded/Loaded は
            // どちらも発火する——この固定はそこ（＝合図が本当に届くこと）を実物の窓で確かめる。
            var rebuilt = 0;
            var host = new Grid();
            ReparentRebuild.Watch(host, () => rebuilt++);

            var first = ShowHostWindow(out var firstHost);
            var second = ShowHostWindow(out var secondHost);
            try
            {
                firstHost.Children.Add(host);
                Pump();
                Assert.Equal(0, rebuilt);   // 初めて窓へ載せるのは載せ替えではない（作り直さない）

                firstHost.Children.Remove(host);
                secondHost.Children.Add(host);   // DropOnto/MergeWindows と同じ形（同一パスで外して足す）
                Pump();
                Assert.Equal(1, rebuilt);

                secondHost.Children.Remove(host);
                firstHost.Children.Add(host);
                Pump();
                Assert.Equal(2, rebuilt);

                // 窓から外しただけ（Loaded が来ない）では作り直さない＝見えない器を作らない。
                firstHost.Children.Remove(host);
                Pump();
                Assert.Equal(2, rebuilt);
            }
            finally
            {
                first.Close();
                second.Close();
            }
        });
    }

    /// <summary>実物の窓を1つ出して、その中の器を返す（<see cref="ReparentRebuild"/> は
    /// 実際に読み込まれた視覚ツリーでないと働かないので、モックでは確かめられない）。</summary>
    private static Window ShowHostWindow(out Grid host)
    {
        host = new Grid();
        var window = new Window
        {
            Width = 200, Height = 200, ShowInTaskbar = false,
            Content = host,
        };
        window.ShowOffscreen();
        Pump();
        return window;
    }

    /// <summary>溜まっているディスパッチャ処理（Loaded/Unloaded の配布を含む）を流し切る。</summary>
    private static void Pump()
    {
        for (var i = 0; i < 3; i++)
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.SystemIdle);
    }

    [Fact]
    public void 項目のDisposeは冪等()
    {
        RunSta(() =>
        {
            var count = 0;
            var item = NewItem("X", dispose: () => count++);
            item.Dispose();
            item.Dispose();
            Assert.Equal(1, count);
        });
    }

    [Fact]
    public void タブが増えてもキャプションボタンとドラッグ領域は帯に残る()
    {
        RunSta(() =>
        {
            var window = NewWindow();
            for (var i = 0; i < 12; i++)
                window.AddItem(NewItem($"とても長いタブのタイトル {i}"));

            const double barWidth = 500;
            window.TitleBar.Measure(new Size(barWidth, 34));
            window.TitleBar.Arrange(new Rect(0, 0, barWidth, 34));
            window.TitleBar.UpdateLayout();

            // タブ帯は残り幅で打ち切られ、あふれた分はスクロールへ回る（＝伸び続けない）。
            Assert.True(window.TabStripScrollViewer.ScrollableWidth > 0, "あふれた分はスクロールで送る");

            // キャプションボタンは帯の右端に収まり、タブ帯との間にはウィンドウ移動用の掴みしろが残る。
            var buttonsLeft = window.CaptionButtons.TransformToAncestor(window.TitleBar)
                .Transform(new Point(0, 0)).X;
            var stripRight = window.TabStripScrollViewer.TransformToAncestor(window.TitleBar)
                .Transform(new Point(window.TabStripScrollViewer.ActualWidth, 0)).X;

            // キャプションボタンのスタイルは App のテーマ辞書（DynamicResource）なので、ここでは既定の Button になり
            // 幅が Path の中身なりの端数になる。レイアウト丸めの 1px 未満の差は許容する。
            Assert.Equal(barWidth - window.CaptionButtons.ActualWidth, buttonsLeft, tolerance: 1.0);
            Assert.True(buttonsLeft - stripRight >= 48, $"掴みしろが足りない（{buttonsLeft - stripRight}px）");
        });
    }

    [Fact]
    public void タブ一覧はタブ帯と同じ並びの全件を映す()
    {
        RunSta(() =>
        {
            var window = NewWindow();
            var a = NewItem("A");
            var b = NewItem("B");
            window.AddItem(a);
            window.AddItem(b);

            // 一覧は帯と同じ実体（_items）を直接映す＝あふれても件数も並びもズレない。
            Assert.Same(window.TabStripItems.ItemsSource, window.TabOverflowList.ItemsSource);
            Assert.Equal(new[] { a, b }, window.TabOverflowList.ItemsSource.Cast<DetachedItem>());

            window.RemoveItem(a, dispose: true);
            Assert.Equal(new[] { b }, window.TabOverflowList.ItemsSource.Cast<DetachedItem>());
        });
    }

    private static DetachedPaneWindow NewWindow()
        => new(NewManager(new Window()));

    /// <summary>本体（ShellWindow）と同じく、窓は DetachedPaneWindow で作る。</summary>
    private static DetachedWindowManager NewManager(Window owner)
        => new(owner, manager => new DetachedPaneWindow(manager).PlaceOffscreen(),
            placementFile: System.IO.Path.Combine(System.IO.Path.GetTempPath(), "loomo-tests", $"detached-window-{Guid.NewGuid():N}.json"));   // 人の置き場所を書き換えない

    private static DetachedItem NewItem(string title, Action? dispose = null)
        => new(DetachKind.EditorMirror, title, new Border(), icon: null, dispose: dispose);

    private static void RunSta(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { exception = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (exception is not null) throw exception;
    }
}
