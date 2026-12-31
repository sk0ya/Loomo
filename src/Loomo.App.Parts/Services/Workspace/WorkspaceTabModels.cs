using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Services;
using Editor.Controls;
using Editor.Controls.Git;
using Editor.Controls.Themes;
using Terminal.Settings;
using Terminal.Tabs;


namespace sk0ya.Loomo.App.Services;

/// <summary>ワークスペース内のタブ実体モデル（端末／エディタ／ブラウザの各タブと、
/// ワークスペース単位のタブ集合）。エディタタブは起動を速くするため遅延実体化する。</summary>
internal sealed class TerminalTab(Guid id, TerminalTabView view)
{
    public Guid Id { get; } = id;
    public TerminalTabView View { get; } = view;

    /// <summary>人が付けた名前（未設定は null）。ワークスペース切替で TABS の行が作り直されても名前が
    /// 残るよう、生きたタブの側に持つ（スナップショットへも書く、§34）。変わる値を持つので record にはしない
    /// （値の等価・ハッシュに名前が混ざらないように）。</summary>
    public string? CustomName { get; set; }

    /// <summary>人が付けた色の鍵（§24.63）。名前と同じ理由で生きたタブの側に持つ。</summary>
    public string? ColorKey { get; set; }

    /// <summary>人が付けたメモ（§24.73）。名前・色と同じ理由で生きたタブの側に持つ。</summary>
    public string? Note { get; set; }

    /// <summary>最後に見た時刻。閉じたあとに直前に見ていたタブへ戻るため（§24.44）。保存はしない。</summary>
    public DateTime LastSeenUtc { get; set; }
}
    /// <summary><see cref="VirtualTitle"/> は仮想ドキュメント（設定の長文項目など）を開いたタブの表示名。
    /// 仮想ドキュメントは FilePath を持たないため、タブ名はこの値から決める（通常ファイルは null）。</summary>
    /// <summary>エディタタブ。起動を速くするため <see cref="Control"/>（VimEditorControl の生成＋ファイル
    /// 読込＋Git差分）は<b>初回アクセス時に遅延実体化</b>する。復元直後は <see cref="Pending"/> に保存済み
    /// スナップショットだけを持ち、アクティブ化や本文取得で初めて実体化する。未実体化のままでもタブ strip・
    /// 永続化・パス重複判定が壊れないよう、メタ情報は <see cref="PeekFilePath"/> 等で実体化せずに読める。</summary>
internal sealed record EditorTab(Guid Id)
    {
        private VimEditorControl? _control;

        /// <summary>未実体化タブの実体化処理（コントロール生成→<see cref="SetControl"/>→Pending から本文復元）。
        /// <see cref="Control"/> の初回アクセスで呼ばれる。</summary>
        public Action<EditorTab>? Realizer { get; init; }

        /// <summary>未実体化の間だけ保持する保存済みスナップショット（実体化時に消費して null になる）。</summary>
        public EditorTabSnapshot? Pending { get; set; }

        public string? VirtualTitle { get; set; }

        /// <summary>最後に見た時刻（§24.29）。上限を超えたとき、いちばん長く見ていないタブから棚へ下げる。</summary>
        public DateTime LastSeenUtc { get; set; }

        /// <summary>ピン留め（§24.29）。上限の枚数に数えず、自動では棚へ下げない。</summary>
        public bool IsPinned { get; set; }

        /// <summary>復元待ちの抜粋タブ（§35.3）。実体化で抜粋を組み直して消費する。</summary>
        public ExcerptTabSnapshot? PendingExcerpt { get; set; }

        /// <summary>コントロールが既に実体化済みか（実体化せずに判定）。</summary>
        public bool IsRealized => _control is not null;

        /// <summary>実体化処理の途中でコントロールを確定する。Pending 復元（LoadFile→BufferChanged で
        /// <see cref="Control"/> へ再入する）より<b>前</b>に呼ぶことで無限再帰を防ぐ。</summary>
        public void SetControl(VimEditorControl control) => _control = control;

        /// <summary>コントロール。未実体化なら初回アクセスでここで実体化する。</summary>
        public VimEditorControl Control
        {
            get
            {
                if (_control is null)
                    Realizer!(this);
                return _control!;
            }
        }

        /// <summary>実体化せずに読めるファイルパス（実体化済みなら現値、未実体化なら保存値）。</summary>
        public string? PeekFilePath => _control?.FilePath ?? Pending?.FilePath;
        /// <summary>実体化せずに読める変更フラグ。</summary>
        public bool PeekIsModified => _control?.IsModified ?? Pending?.IsModified ?? false;
        /// <summary>実体化せずに読める仮想ドキュメント判定（未実体化タブは復元待ちの抜粋タブだけが true）。</summary>
        public bool PeekIsVirtual => _control?.IsVirtualDocument ?? PendingExcerpt is not null;

        /// <summary>タブの帯に出す名前の元（仮想ドキュメントは表示名、それ以外はファイルパス）。</summary>
        public string? PeekTitleSource => PeekIsVirtual && !string.IsNullOrEmpty(VirtualTitle) ? VirtualTitle : PeekFilePath;
    }
internal sealed record BrowserTab(Guid Id, WebView2CompositionControl InitialView)
    {
        /// <summary>いま載せているコントロール。ブラウザプロセスが落ちた WebView2 は二度と描かないので
        /// 作り直して差し替える（§21.5.3）＝タブの寿命の間で固定ではない。</summary>
        public WebView2CompositionControl View { get; set; } = InitialView;

        /// <summary>最後に見た時刻（§24.29）。<see cref="EditorTab.LastSeenUtc"/> と同じ。</summary>
        public DateTime LastSeenUtc { get; set; }

        /// <summary>ピン留め（§24.29）。</summary>
        public bool IsPinned { get; set; }

        /// <summary>このタブで何を調べ始めたか（§41.12。右クリック「ブラウザへ送る」で付き、子のタブへ引き継ぐ）。</summary>
        public BrowserSearchOrigin? SearchOrigin { get; set; }

        /// <summary>人が開いた「新しいタブ」か（§41.15。空白のページは、ポップアップや HTML を流し込むタブも使うので URL では分からない）。</summary>
        public bool IsStartPage { get; init; }

        /// <summary>最後に得たページタイトル。WebView2未実体化時の保存・復元にも使用する。</summary>
        public string? Title { get; set; }

        /// <summary>いま出すべき題。<b>読み込み前・読み込み中の空の DocumentTitle で上書きしない</b>
        /// ——復元したタブは実体化した瞬間に <c>DocumentTitle</c> が空なので、素直に読むと
        /// 覚えていた題が消えて「開くまで名前が出ない」タブになる（保存も同じ値を書くので次の起動へ伝染する）。</summary>
        public string? CurrentTitle
        {
            get
            {
                var live = View.TryCore()?.DocumentTitle;
                return string.IsNullOrWhiteSpace(live) ? Title : live;
            }
        }

        /// <summary>まだ CoreWebView2 を生成していない間の遷移先 URL（実体化時にここへナビゲートする）。
        /// 起動を速くするため Browser ペインが見えるまで WebView2 生成を遅らせる。</summary>
        public string? PendingUrl { get; set; }

        /// <summary>CoreWebView2 の生成を開始済みか（多重生成・多重ナビゲートの防止）。</summary>
        public bool RealizationStarted { get; set; }

        /// <summary>最後に「いま見ているタブ」だった時刻。前に出したとき・実体化したとき・見回りのたびに進める。
        /// 裏に回ってからの長さは今との差で測る（<see cref="LastSeenUtc"/> は前に出した瞬間しか持たないので使えない）。</summary>
        public DateTime LastShownUtc { get; set; }

        /// <summary>見ていないので休ませた（ページを閉じてメモリを空けた）タブか。次に実体化したら下ろす。</summary>
        public bool IsSleeping { get; set; }

        /// <summary>描画プロセスが落ちて読み直した回数（読み込みが通ったら 0 に戻す）。
        /// 確実に描画を殺すページで読み直しの堂々巡りに入らないための歯止め。</summary>
        public int RendererReloads { get; set; }

        /// <summary>読み込み中か。タブごとに持つ——ツールバーの「更新／停止」は
        /// <b>いま見ているタブ</b>の状態を出すので、裏のタブの読み込みに引きずられてはいけない。</summary>
        public bool IsLoading { get; set; }

        /// <summary>最後に読み込みが通った時刻と、そのとき軌跡へ渡した URL。
        /// 次の遷移がページ自身のリダイレクトかどうかの判定に使う（<see cref="BrowserRedirectHop"/>）。</summary>
        public DateTime? LastCompletedUtc { get; set; }
        public string? LastCompletedUrl { get; set; }

        /// <summary>いま進行中の遷移が中継ページからのリダイレクトなら、置き換える軌跡の URL（中継ページ）。</summary>
        public string? RedirectFromUrl { get; set; }
    }

/// <summary>ワークスペースごとの端末タブ。生きた <see cref="TerminalTabView"/> をここで抱えたまま
/// ワークスペース切替をまたぐ。プロセスをまたぐ保持は常駐ホスト（§34）の受け持ちで、スナップショットには
/// タブの ID・名前・cwd・分割木だけを書く。</summary>
internal sealed class TerminalWorkspaceTabs
    {
        /// <summary>持ち主のワークスペース。null はワークスペースを開く前の仮の集合（常駐させない）。</summary>
        public Guid? WorkspaceId { get; init; }
        public List<TerminalTab> Tabs { get; } = new();
        /// <summary>別ウィンドウへ移したタブ（§21.4.1）。ペインの並びには居ないが、この部屋の持ち物のまま——ワークスペースを
        /// 切り替えて窓が閉じても、シェルごとここに残り、戻ってきたときに同じ窓へ載る。</summary>
        public List<TerminalTab> Detached { get; } = new();
        /// <summary>ペインの並びと別ウィンドウの両方。</summary>
        public IEnumerable<TerminalTab> AllTabs => Tabs.Concat(Detached);
        public Guid? ActiveTabId { get; set; }
        public int NextTabNumber { get; set; } = 1;
        public bool IsInitialized { get; set; }
        public ViewportNodeSnapshot? ViewLayout { get; set; }
    }

internal sealed class EditorWorkspaceTabs
    {
        public List<EditorTab> Tabs { get; } = new();
        public Guid? ActiveTabId { get; set; }
        public bool IsInitialized { get; set; }
    }

internal sealed class BrowserWorkspaceTabs
    {
        public List<BrowserTab> Tabs { get; } = new();
        public Guid? ActiveTabId { get; set; }
        public bool IsInitialized { get; set; }
        public ViewportNodeSnapshot? ViewLayout { get; set; }
}

