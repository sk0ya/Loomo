using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>ドックモード（袖なし＝IDE 風ツールウィンドウ）の状態機械。</summary>
public class DockLayoutCoordinatorTests
{
    private static DockLayoutCoordinator Active()
    {
        var dock = new DockLayoutCoordinator();
        dock.Enter();
        dock.EnsureCenterPane(_ => true);
        return dock;
    }

    [Theory]
    [InlineData(PaneKind.Editor, DockRegion.Center)]
    // ターミナルは中央＝自分で打つ面（下の高さでは打つ場所として足りない）。
    [InlineData(PaneKind.Terminal, DockRegion.Center)]
    [InlineData(PaneKind.Browser, DockRegion.Center)]
    [InlineData(PaneKind.EditorSupport, DockRegion.Right)]
    [InlineData(PaneKind.Git, DockRegion.Bottom)]
    public void Default_regions(PaneKind kind, DockRegion expected)
        => Assert.Equal(expected, Active().RegionOf(kind));

    /// <summary>ターミナルは中央の面で、並びは<b>エディタの次・AI より前</b>。
    /// <para>下の領域は主役を押しのけない高さしか取らないので、覗きに行く場所にはなっても
    /// 居座って打つ場所にはならない。打っている間はそれが主役——中央で本文と同じ大きさを取る。</para></summary>
    [Fact]
    public void Terminal_is_a_center_pane_ahead_of_the_browser()
    {
        var dock = Active();
        var center = dock.PanesIn(DockRegion.Center).ToList();

        Assert.Equal(DockRegion.Center, dock.RegionOf(PaneKind.Terminal));
        Assert.True(center.IndexOf(PaneKind.Terminal) < center.IndexOf(PaneKind.Browser));
        Assert.Equal(PaneKind.Editor, center[0]);          // 中央の先頭＝立ち上がりに立つ面
        Assert.Equal(PaneKind.Terminal, center[1]);
        Assert.DoesNotContain(PaneKind.Terminal, dock.PanesIn(DockRegion.Bottom));
    }

    /// <summary>帯に並ぶ面は全部どこかの領域に居て、既定の割り当ても漏れが無い。</summary>
    [Fact]
    public void Every_docked_pane_kind_has_a_place()
    {
        var dock = Active();
        foreach (var kind in DockLayoutCoordinator.DockOrder)
        {
            Assert.Contains(kind, DockLayoutCoordinator.DefaultRegions.Keys);
            Assert.True(dock.IsInTile(kind) || dock.IsDocked(kind));
        }
    }

    /// <summary>Diff はドックに出さない（ドック中の差分は別ウィンドウで開く）。
    /// FocusPane 経由で開こうとしても中央に立たない。</summary>
    [Fact]
    public void Diff_never_appears_in_the_dock()
    {
        Assert.DoesNotContain(PaneKind.Diff, DockLayoutCoordinator.DockOrder);
        Assert.DoesNotContain(PaneKind.Diff, DockLayoutCoordinator.DefaultRegions.Keys);
        Assert.False(DockLayoutCoordinator.IsDockable(PaneKind.Diff));

        var dock = Active();
        var center = dock.CenterPane;
        Assert.False(dock.Open(PaneKind.Diff));
        Assert.False(dock.Place(PaneKind.Diff, DockRegion.Bottom));
        Assert.Equal(center, dock.CenterPane);
        Assert.Null(dock.BottomPane);
        Assert.DoesNotContain(PaneKind.Diff, dock.OpenPanes());
    }

    /// <summary>トレースはドックに出さない。
    /// <para>部屋の面としては出しておらず（集中モードの並びにもビュー・スイッチャーにも居ない）、
    /// ドックの帯だけがその面を出す唯一の入口になっていた——ドック状態にしただけで TRACE が
    /// 現れるのはそれが理由。帯にも既定の割り当てにも置かない。</para></summary>
    [Fact]
    public void Trace_never_appears_in_the_dock()
    {
        Assert.DoesNotContain(PaneKind.Trace, DockLayoutCoordinator.DockOrder);
        Assert.DoesNotContain(PaneKind.Trace, DockLayoutCoordinator.DefaultRegions.Keys);
        Assert.False(DockLayoutCoordinator.IsDockable(PaneKind.Trace));

        var dock = Active();
        Assert.DoesNotContain(PaneKind.Trace, dock.PanesIn(DockRegion.Center));
        Assert.DoesNotContain(PaneKind.Trace, dock.PanesIn(DockRegion.Bottom));
        Assert.DoesNotContain(PaneKind.Trace, dock.PanesIn(DockRegion.Right));
        Assert.DoesNotContain(PaneKind.Trace, dock.OpenPanes());
    }

    /// <summary>トレースを抱えた古い保存（既定に居た頃の部屋）を復元しても出さない。
    /// <para>帯に出ない面の <c>RegionOf</c> は既定の中央を返すので、保存された割り当てを
    /// そのまま信じると取っ手の無い面が中央に立ってしまう。保存へも書き戻さない。</para></summary>
    [Fact]
    public void Restore_drops_a_saved_trace_placement()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(
            active: true,
            regions: [new(PaneKind.Trace, DockRegion.Bottom)],
            centerPane: PaneKind.Trace,
            centerClosed: false,
            bottomPane: PaneKind.Trace,
            rightPane: null,
            bottomHeight: null,
            rightWidth: null);
        dock.DropInapplicable(_ => true);

        Assert.Equal(PaneKind.Editor, dock.CenterPane);   // 中央は並び順の先頭が立つ
        Assert.Null(dock.BottomPane);
        Assert.DoesNotContain(PaneKind.Trace, dock.OpenPanes());
        Assert.DoesNotContain(PaneKind.Trace, dock.ChangedRegions().Select(pair => pair.Key));
    }

    /// <summary>中央も「同時に1枚」。立て替えても居るのは1枚だけ。</summary>
    [Fact]
    public void Center_holds_one_pane_at_a_time()
    {
        var dock = Active();
        Assert.Equal(PaneKind.Editor, dock.CenterPane);   // 並び順の先頭＝エディタ

        Assert.True(dock.Toggle(PaneKind.Browser));
        Assert.Equal(PaneKind.Browser, dock.CenterPane);
        Assert.True(dock.IsOpen(PaneKind.Browser));
        Assert.False(dock.IsOpen(PaneKind.Editor));      // 中央も1枚だけ
    }

    /// <summary>中央も畳める。
    /// <para>下や右に面が出ていようと出ていまいと、閉じると言われたら閉じる。ここで次の面を
    /// 繰り上げていたせいで、閉じたはずの中央が別の面に切り替わるだけになっていた。</para></summary>
    [Fact]
    public void Closing_the_center_leaves_it_empty()
    {
        var dock = Active();
        dock.Toggle(PaneKind.Git);                       // 下に道具を1つ出しておく
        Assert.Equal(PaneKind.Editor, dock.CenterPane);

        Assert.True(dock.Close(DockRegion.Center));
        Assert.Null(dock.CenterPane);
        Assert.True(dock.CenterClosed);
        Assert.Equal(PaneKind.Git, dock.BottomPane);   // 下はそのまま

        // 組み立てのたびに呼ばれる場所。閉じた中央を埋め直さない。
        dock.EnsureCenterPane(_ => true);
        Assert.Null(dock.CenterPane);
    }

    /// <summary>出ている面は<b>中央→下→右</b>の順で数える。畳んだ面から現在地（フォーカス）を
    /// 渡す先も、親から外してはいけない面も、この並びで決まる。</summary>
    [Fact]
    public void Open_panes_are_listed_center_first()
    {
        var dock = Active();
        dock.Toggle(PaneKind.Git);
        dock.Toggle(PaneKind.EditorSupport);

        Assert.Equal(
            new[] { PaneKind.Editor, PaneKind.Git, PaneKind.EditorSupport },
            dock.OpenPanes());

        // 中央を畳んでも、残って見えている面は順に並ぶ（＝渡す先がある）。
        dock.Close(DockRegion.Center);
        Assert.Equal(new[] { PaneKind.Git, PaneKind.EditorSupport }, dock.OpenPanes());

        dock.Close(DockRegion.Bottom);
        dock.Close(DockRegion.Right);
        Assert.Empty(dock.OpenPanes());   // 1枚も出ていない＝現在地ごと捨てる場面
    }

    /// <summary>モードの外では何も出ていない（分割・集中の見え方をドックの状態で語らない）。</summary>
    [Fact]
    public void Inactive_reports_no_open_panes()
    {
        var dock = Active();
        dock.Toggle(PaneKind.Git);
        dock.Exit();

        Assert.Empty(dock.OpenPanes());
    }

    /// <summary>帯のアイコンからも同じ（出ている面をもう一度押す＝畳む）。戻せば印も下りる。</summary>
    [Fact]
    public void The_center_icon_closes_and_reopens()
    {
        var dock = Active();

        Assert.True(dock.Toggle(PaneKind.Editor));
        Assert.Null(dock.CenterPane);
        Assert.True(dock.CenterClosed);

        Assert.True(dock.Toggle(PaneKind.Browser));
        Assert.Equal(PaneKind.Browser, dock.CenterPane);
        Assert.False(dock.CenterClosed);
    }

    /// <summary>閉じてあったことは次の起動へ持ち越す（開き直すのは押した人の仕事）。</summary>
    [Fact]
    public void A_closed_center_stays_closed_across_restore()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(
            active: true,
            regions: null,
            centerPane: null,
            centerClosed: true,
            bottomPane: PaneKind.Git,
            rightPane: null,
            bottomHeight: null,
            rightWidth: null);

        dock.DropInapplicable(_ => true);

        Assert.Null(dock.CenterPane);
        Assert.True(dock.CenterClosed);
        Assert.Equal(PaneKind.Git, dock.BottomPane);
    }

    /// <summary>ドックを一度も組んでいない部屋は、既定の見え方で開く
    /// （中央＝本文・下＝シェル・右＝脇の面）。ドックは新しい部屋の既定モードなので、
    /// ここが空だと「帯のアイコンを総当たりするまで何も出ていない部屋」が第一印象になる。</summary>
    [Theory]
    [InlineData(false)]   // 保存そのものが無い部屋（作られたばかり）
    [InlineData(true)]    // 印より前の保存で、痕跡が無い部屋（分割・集中のまま毎回の保存で書かれただけ）
    public void A_room_that_never_used_the_dock_opens_with_the_default_tools(bool hasSnapshot)
    {
        var dock = new DockLayoutCoordinator();
        // 表示状態はモードを問わず毎回書き出すので、ドックへ一度も入っていない部屋にも
        // 「下も右も null」のドック状態が保存されている——ここを「保存が無いこと」で判定すると、
        // 既存の部屋が初めてドックを押したときこそ中央だけの空っぽで迎えることになる。
        dock.Restore(active: true, snapshot: hasSnapshot ? new DockSnapshot() : null);
        dock.EnsureCenterPane(_ => true);

        Assert.Equal(PaneKind.Editor, dock.CenterPane);
        Assert.Equal(DockLayoutCoordinator.InitialBottomPane, dock.BottomPane);
        Assert.Equal(DockLayoutCoordinator.InitialRightPane, dock.RightPane);
    }

    /// <summary>初回の既定は<b>一度きりにならない</b>——自分が書いた既定を、次の起動で人の意思と
    /// 読み違えない。
    /// <para>初回の見え方（下＝道具・右＝脇の面）はドック中でなくても次の保存に乗るので
    /// （<c>CaptureInto</c> はモードを問わず <c>CaptureSnapshot</c> を書く）、中身だけで組んだ部屋を
    /// 見分けると、<b>ドックを一度も押していない部屋が保存1回で「組んだ部屋」に化ける</b>。
    /// そうなると既定を変えてもその部屋には二度と届かず、下に出しようのない面（＝落とされて空）で
    /// 迎えることになる——ターミナルが中央へ移ったときに実際これを踏んだ。</para></summary>
    [Fact]
    public void The_initial_view_survives_a_save_made_outside_the_dock()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(active: false, snapshot: null);   // 分割・集中のまま開いた部屋
        Assert.False(dock.Configured);

        // モードを問わず書かれる保存。初回の既定がそのまま乗る。
        var saved = dock.CaptureSnapshot();
        Assert.False(saved.Configured);
        Assert.Equal(DockLayoutCoordinator.InitialBottomPane, saved.BottomPane);

        // 次の起動でその保存を読んでも、まだ組んでいない部屋として迎える。
        var next = new DockLayoutCoordinator();
        next.Restore(active: true, snapshot: saved);
        next.EnsureCenterPane(_ => true);

        Assert.Equal(PaneKind.Editor, next.CenterPane);
        Assert.Equal(DockLayoutCoordinator.InitialBottomPane, next.BottomPane);
        Assert.Equal(DockLayoutCoordinator.InitialRightPane, next.RightPane);
    }

    /// <summary>旧版が書いた既定（下＝ターミナル）も同じ——印が <c>false</c> なら中身は見ない。
    /// 見てしまうと、ターミナルが中央へ移った今、下に出しようのない面が落とされて空になる。</summary>
    [Fact]
    public void A_stale_default_from_an_older_version_is_not_mistaken_for_an_arrangement()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(
            active: true,
            snapshot: new DockSnapshot {
                Configured = false,                 // ドックへは一度も入っていない
                BottomPane = PaneKind.Terminal,     // 旧版の初回既定がそのまま乗っただけ
                RightPane = PaneKind.EditorSupport,
            });
        dock.EnsureCenterPane(_ => true);

        Assert.Equal(DockLayoutCoordinator.InitialBottomPane, dock.BottomPane);
        Assert.Equal(DockLayoutCoordinator.InitialRightPane, dock.RightPane);
    }

    /// <summary>畳んであったことは次の起動へ持ち越す——組んだことのある部屋の null は「畳んである」で、
    /// 既定で埋め直すと畳む操作が無かったことになる。
    /// <para><c>Configured</c> の印はこれを足した後の保存にしか無いので、それ以前の保存は<b>中身</b>で
    /// 見分ける（立てた面・閉じた中央・動かした割り当てのどれか）。印だけで判ると、ターミナルを
    /// わざわざ畳んでドックで暮らしていた部屋が、更新したとたん既定で埋め直される
    /// ——実機の保存（`centerPane: 1, bottomPane: null, rightPane: 4`）で踏んだ。</para></summary>
    [Theory]
    [MemberData(nameof(ArrangedDocks))]
    public void An_arranged_dock_keeps_its_collapsed_regions(DockSnapshot snapshot)
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(active: true, snapshot: snapshot);
        dock.EnsureCenterPane(_ => true);

        Assert.Equal(PaneKind.Editor, dock.CenterPane);
        Assert.Null(dock.BottomPane);
        Assert.Null(dock.RightPane);
    }

    public static TheoryData<DockSnapshot> ArrangedDocks() => new()
    {
        // 印のある保存（これ以降に書かれたもの）
        new DockSnapshot { Configured = true, CenterPane = PaneKind.Editor },
        // 印より前の保存：中央に面が立っている
        new DockSnapshot { CenterPane = PaneKind.Editor },
        // 印より前の保存：割り当てを動かしてある（中央を空にしたまま畳んだ部屋）
        new DockSnapshot {
            CenterPane = PaneKind.Editor,
            Placements = [new DockPlacementSnapshot { Kind = PaneKind.Git, Region = DockRegion.Right }],
        },
    };

    /// <summary>旧版で<b>下に端末を出して暮らしていた</b>部屋（印が無く、端末は当時の既定どおり下なので
    /// 明示の割り当ても無い）は「組んだ部屋」と読む——そこまでは正しい。ただし保存された下の面は
    /// 既定が中央へ引っ越した今、下から出せない。落として畳むと更新の初回が<b>下は空・端末はどこにも
    /// 立たない</b>姿になるので、組んでいない部屋と同じ既定でその領域を埋める。</summary>
    [Fact]
    public void An_old_bottom_terminal_is_rehomed_to_the_default_instead_of_collapsing()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(
            active: true,
            snapshot: new DockSnapshot {
                // Configured は無い（この項目より前の保存）＝中身で見分ける経路
                CenterPane = PaneKind.Editor,
                BottomPane = PaneKind.Terminal,   // 旧版の既定のまま下に出していた
            });
        dock.EnsureCenterPane(_ => true);

        Assert.Equal(PaneKind.Editor, dock.CenterPane);
        Assert.Equal(DockLayoutCoordinator.InitialBottomPane, dock.BottomPane);
    }

    /// <summary>読み替えるのは<b>既定の引っ越しで出せなくなった面</b>だけ。自分で動かした面
    /// （明示の割り当てがある）の食い違いは、これまでどおり落とす——勝手に別の道具で埋めない。</summary>
    [Fact]
    public void A_pane_the_user_moved_elsewhere_is_not_rehomed()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(
            active: true,
            snapshot: new DockSnapshot {
                Configured = true,
                CenterPane = PaneKind.Editor,
                BottomPane = PaneKind.Git,
                Placements = [new DockPlacementSnapshot { Kind = PaneKind.Git, Region = DockRegion.Right }],
            });
        dock.EnsureCenterPane(_ => true);

        Assert.Null(dock.BottomPane);
    }

    /// <summary>中央を閉じたまま何も出していない部屋も「組んだ部屋」——畳んだ中央を既定で
    /// 埋め直さないのと同じ理由で、下／右も埋めない。</summary>
    [Fact]
    public void A_dock_closed_down_to_nothing_is_still_an_arranged_dock()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(active: true, snapshot: new DockSnapshot { CenterClosed = true });
        dock.EnsureCenterPane(_ => true);

        Assert.Null(dock.CenterPane);
        Assert.True(dock.CenterClosed);
        Assert.Null(dock.BottomPane);
        Assert.Null(dock.RightPane);
    }

    /// <summary>ドックへ入れば印が立ち、保存にも乗る（次の起動から畳んだ状態がその人の選択になる）。
    /// 分割・集中のまま保存された部屋には立たない——毎回書かれる保存を「組んだ証拠」にしないため。</summary>
    [Fact]
    public void Entering_the_dock_marks_the_room_as_configured()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(active: false, snapshot: null);
        Assert.False(dock.Configured);
        Assert.False(dock.CaptureSnapshot().Configured);

        dock.Enter();
        Assert.True(dock.Configured);
        Assert.True(dock.CaptureSnapshot().Configured);

        // モードを出ても印は下りない（畳んである状態は以前の選択のまま残る）。
        dock.Exit();
        Assert.True(dock.CaptureSnapshot().Configured);
    }

    /// <summary>中央の面を下／右へ移したら、中央には次の面が立つ（空にはしない）。</summary>
    [Fact]
    public void Moving_the_center_pane_away_promotes_another()
    {
        var dock = Active();
        Assert.Equal(PaneKind.Editor, dock.CenterPane);

        dock.Place(PaneKind.Editor, DockRegion.Bottom);
        Assert.Null(dock.CenterPane);            // 移した直後は空
        dock.EnsureCenterPane(_ => true);
        Assert.Equal(PaneKind.Terminal, dock.CenterPane);   // 中央の並びはエディタの次がターミナル
        Assert.Equal(PaneKind.Editor, dock.BottomPane);
    }

    /// <summary>中央に置ける面が1つも無ければ空のまま（案内を出す側の判断に委ねる）。</summary>
    [Fact]
    public void Center_stays_empty_when_nothing_can_live_there()
    {
        var dock = Active();
        foreach (var kind in dock.PanesIn(DockRegion.Center).ToList())
            dock.Place(kind, DockRegion.Bottom);
        dock.EnsureCenterPane(_ => true);

        Assert.Null(dock.CenterPane);
    }

    /// <summary>ドックモードでないうちは、どのペインもタイルから抜けない
    /// （割り当ては持っていても、分割・集中モードの見え方を変えてはいけない）。</summary>
    [Fact]
    public void Inactive_keeps_every_pane_in_the_tile()
    {
        var dock = new DockLayoutCoordinator();
        Assert.True(dock.IsInTile(PaneKind.Git));
        Assert.False(dock.IsOpen(PaneKind.Git));
        Assert.False(dock.Toggle(PaneKind.Git) && dock.IsOpen(PaneKind.Git));
    }

    [Fact]
    public void Toggle_opens_then_collapses()
    {
        var dock = Active();
        Assert.True(dock.Toggle(PaneKind.Git));
        Assert.Equal(PaneKind.Git, dock.BottomPane);
        Assert.True(dock.IsOpen(PaneKind.Git));

        Assert.True(dock.Toggle(PaneKind.Git));
        Assert.Null(dock.BottomPane);
        Assert.False(dock.IsOpen(PaneKind.Git));
    }

    /// <summary>同じ領域は1枚だけ。別の面を押したら差し替わる（アイコンがタブを兼ねる）。</summary>
    [Fact]
    public void One_pane_per_region()
    {
        var dock = Active();
        dock.Toggle(PaneKind.Git);
        dock.Place(PaneKind.Viewer, DockRegion.Bottom);

        Assert.Equal(PaneKind.Viewer, dock.BottomPane);
        Assert.False(dock.IsOpen(PaneKind.Git));
    }

    /// <summary>下と右は独立して開ける。</summary>
    [Fact]
    public void Regions_are_independent()
    {
        var dock = Active();
        dock.Toggle(PaneKind.Git);
        dock.Toggle(PaneKind.EditorSupport);

        Assert.Equal(PaneKind.Git, dock.BottomPane);
        Assert.Equal(PaneKind.EditorSupport, dock.RightPane);
    }

    /// <summary>出ていた面を移したら、行き先で開き直す（畳んだままだとどこへ消えたのか判らない）。</summary>
    [Fact]
    public void Moving_an_open_pane_reopens_it_in_the_new_region()
    {
        var dock = Active();
        dock.Toggle(PaneKind.Git);

        Assert.True(dock.Place(PaneKind.Git, DockRegion.Right));
        Assert.Null(dock.BottomPane);
        Assert.Equal(PaneKind.Git, dock.RightPane);
        Assert.True(dock.IsOpen(PaneKind.Git));
    }

    /// <summary>中央へ移したら領域からは消え、そのまま中央に立つ。</summary>
    [Fact]
    public void Moving_to_center_puts_the_pane_on_the_center()
    {
        var dock = Active();
        dock.Toggle(PaneKind.Git);

        Assert.True(dock.Place(PaneKind.Git, DockRegion.Center));
        Assert.Null(dock.BottomPane);
        Assert.True(dock.IsInTile(PaneKind.Git));
        Assert.False(dock.IsDocked(PaneKind.Git));
        Assert.Equal(PaneKind.Git, dock.CenterPane);
    }

    [Fact]
    public void Panes_in_a_region_follow_the_bar_order()
    {
        var bottom = Active().PanesIn(DockRegion.Bottom).ToList();
        Assert.Equal(
            DockLayoutCoordinator.DockOrder.Where(bottom.Contains).ToList(),
            bottom);
    }

    /// <summary>保存は既定との差分だけ（既定を変えたときに保存済みの部屋が置いていかれないように）。</summary>
    [Fact]
    public void Only_changed_regions_are_persisted()
    {
        var dock = Active();
        Assert.Empty(dock.ChangedRegions());

        dock.Place(PaneKind.Git, DockRegion.Right);
        var changed = dock.ChangedRegions().ToList();
        Assert.Single(changed);
        Assert.Equal(PaneKind.Git, changed[0].Key);
        Assert.Equal(DockRegion.Right, changed[0].Value);
    }

    [Fact]
    public void Restore_applies_saved_regions_over_the_defaults()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(
            active: true,
            regions: new[] { new KeyValuePair<PaneKind, DockRegion>(PaneKind.Terminal, DockRegion.Right) },
            centerPane: PaneKind.Browser,
            centerClosed: false,
            bottomPane: PaneKind.Git,
            rightPane: PaneKind.Terminal,
            bottomHeight: 300,
            rightWidth: 400);

        Assert.True(dock.Active);
        Assert.Equal(DockRegion.Right, dock.RegionOf(PaneKind.Terminal));
        Assert.Equal(DockRegion.Bottom, dock.RegionOf(PaneKind.Git));   // 保存に無い面は既定のまま
        Assert.Equal(PaneKind.Browser, dock.CenterPane);
        Assert.Equal(PaneKind.Git, dock.BottomPane);
        Assert.Equal(PaneKind.Terminal, dock.RightPane);
        Assert.Equal(300, dock.BottomHeight);
        Assert.Equal(400, dock.RightWidth);
    }

    /// <summary>廃止した面（ファイル一覧・検索）は、前の配置に残っていても出さない。</summary>
    [Theory]
    [InlineData(PaneKind.Files)]
    [InlineData(PaneKind.Search)]
    public void Restore_drops_retired_panes(PaneKind retired)
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(active: true, regions: [new(retired, DockRegion.Right)], centerPane: PaneKind.Editor, centerClosed: false,
            bottomPane: retired, rightPane: retired, bottomHeight: null, rightWidth: null);

        Assert.Null(dock.BottomPane);
        Assert.Null(dock.RightPane);
        Assert.False(DockLayoutCoordinator.IsDockable(retired));
    }

    /// <summary>領域と食い違う「開いていた面」は捨てる（割り当てを変えた古い保存を復元したとき）。</summary>
    [Fact]
    public void Restore_drops_open_panes_that_no_longer_live_there()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(
            active: true,
            regions: new[] { new KeyValuePair<PaneKind, DockRegion>(PaneKind.Git, DockRegion.Right) },
            centerPane: PaneKind.Viewer,   // 中央の面ではない
            centerClosed: false,
            bottomPane: PaneKind.Git,      // もう下には居ない
            rightPane: PaneKind.Browser,    // もともと右ではない
            bottomHeight: null,
            rightWidth: null);

        Assert.Null(dock.CenterPane);
        Assert.Null(dock.BottomPane);
        Assert.Null(dock.RightPane);
        Assert.Equal(DockLayoutCoordinator.DefaultBottomHeight, dock.BottomHeight);
        Assert.Equal(DockLayoutCoordinator.DefaultRightWidth, dock.RightWidth);
    }

    /// <summary>その部屋に無いペインを開いたままにしない。
    /// 中央がそれだった場合は、代わりに立てられる面へ差し替える。</summary>
    [Fact]
    public void Inapplicable_open_panes_are_dropped()
    {
        var dock = Active();
        dock.Toggle(PaneKind.Git);
        Assert.Equal(PaneKind.Git, dock.BottomPane);

        dock.DropInapplicable(kind => kind != PaneKind.Git);
        Assert.Null(dock.BottomPane);

        dock.Place(PaneKind.Git, DockRegion.Center);
        Assert.Equal(PaneKind.Git, dock.CenterPane);
        dock.DropInapplicable(kind => kind != PaneKind.Git);
        Assert.NotNull(dock.CenterPane);
        Assert.NotEqual(PaneKind.Git, dock.CenterPane);
    }

    [Fact]
    public void Sizes_are_clamped()
    {
        var dock = Active();
        dock.SetBottomHeight(5);
        dock.SetRightWidth(10_000);

        Assert.Equal(DockLayoutCoordinator.MinBottomHeight, dock.BottomHeight);
        Assert.Equal(DockLayoutCoordinator.MaxRightWidth, dock.RightWidth);
    }

    /// <summary>モードを出ても割り当てと開いていた面は保つ（戻ったら同じ部屋が戻る）。</summary>
    [Fact]
    public void Exiting_keeps_the_arrangement()
    {
        var dock = Active();
        dock.Toggle(PaneKind.Git);
        dock.Place(PaneKind.Terminal, DockRegion.Right);

        Assert.True(dock.Exit());
        Assert.False(dock.Active);
        Assert.Equal(PaneKind.Git, dock.BottomPane);
        Assert.Equal(DockRegion.Right, dock.RegionOf(PaneKind.Terminal));

        Assert.True(dock.Enter());
        Assert.True(dock.IsOpen(PaneKind.Git));
    }

    [Fact]
    public void 並べ替えた順は保存と復元をまたぐ()
    {
        var dock = new DockLayoutCoordinator();
        dock.Enter();
        Assert.Null(dock.CaptureSnapshot().Order);   // 既定のままなら書かない

        Assert.True(dock.MoveBefore(PaneKind.Editor, null));   // 末尾へ
        PaneKind[] expected = [PaneKind.Terminal, PaneKind.Browser, PaneKind.Editor];
        Assert.Equal(expected, dock.PanesIn(DockRegion.Center));

        var restored = new DockLayoutCoordinator();
        restored.Restore(active: true, dock.CaptureSnapshot());
        Assert.Equal(expected, restored.PanesIn(DockRegion.Center));

        // 並べ替えていない部屋へ切り替えたら、前の部屋の順を持ち越さない。
        restored.Restore(active: true, new DockSnapshot());
        Assert.Equal([PaneKind.Editor, PaneKind.Terminal, PaneKind.Browser], restored.PanesIn(DockRegion.Center));
    }

    [Fact]
    public void 保存した順に無い面は消えずに既定の隣へ入る()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(active: true, new DockSnapshot { Order = [PaneKind.Browser, PaneKind.Editor, PaneKind.Browser, PaneKind.Diff] });

        Assert.Equal([PaneKind.Browser, PaneKind.Editor, PaneKind.Terminal], dock.PanesIn(DockRegion.Center));
        Assert.Equal([PaneKind.EditorSupport, PaneKind.Viewer, PaneKind.Grabble], dock.PanesIn(DockRegion.Right));
    }
}
