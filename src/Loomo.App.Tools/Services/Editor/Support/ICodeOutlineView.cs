using System.Windows;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// EditorSupport が LSP のコード構造アウトラインを見せる表示面に求めること（実体は Views.CodeOutlineView）。
/// 何を出すかは <see cref="EditorSupportFramePresenter"/> と ShellWindow が決め、表示面はモデルを受けて描き、
/// 押された場所をイベントで返すだけ。表示面の生成は <see cref="EditorSupportOutlinePresenter"/> が受け取る関数に任せる
/// （このアセンブリはビューを知らない）。
/// </summary>
internal interface ICodeOutlineView
{
    /// <summary>EditorSupport の中身の枠へ載せる要素（表示面そのもの）。</summary>
    FrameworkElement Element { get; }

    /// <summary>アウトラインのメンバー名／↦ クリック：ソース上のシンボル名へジャンプ。</summary>
    event EventHandler<SourceLocationActivatedEventArgs>? SourceLocationActivated;

    /// <summary>②パネルの行クリック：別ファイル（または同一ファイル）の該当行を開く（1 始まり）。</summary>
    event EventHandler<FileLocationActivatedEventArgs>? FileLocationActivated;

    /// <summary>案内ページの「インストール」。</summary>
    event EventHandler? InstallRequested;

    /// <summary>案内ページの「LSP 設定を開く」。</summary>
    event EventHandler? OpenLspSettingsRequested;

    /// <summary>案内ページの「導入手順を開く」（URL 付き）。</summary>
    event EventHandler<string>? OpenDocsRequested;

    /// <summary>アウトライン＋②パネルを（作り直して）表示する。<paramref name="currentLine1"/> は 0 で current 無し。</summary>
    void ShowOutline(IReadOnlyList<OutlineNode> roots, int currentLine1, CallPanels panels);

    /// <summary>キャレット追従：ツリーは作り直さず current 付替え＋②差し替えのみ（折りたたみを保つ）。</summary>
    void SetCurrentAndPanels(int currentLine1, CallPanels panels);

    /// <summary>キャレット移動時に current ハイライトだけを即時更新する。</summary>
    void SetCurrent(int currentLine1);

    /// <summary>LSP 解析完了後に②パネルだけを差し替える。</summary>
    void SetPanels(CallPanels panels);

    /// <summary>言語サーバー未接続／未導入の案内を表示する。</summary>
    void ShowNotice(LspNoticeModel.Notice notice);
}
