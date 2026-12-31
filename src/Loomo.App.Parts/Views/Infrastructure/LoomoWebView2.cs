namespace sk0ya.Loomo.App.Views;

/// <summary>
/// 0 サイズで配置されても落ちない WebView2。<b>アプリ内の WebView2 はすべてこれを使う</b>
/// （ブラウザペインのタブ・EditorSupport のプレビュー・切り離しウィンドウの複製）。
///
/// <para>素の <see cref="WebView2CompositionControl"/> は幅か高さ 0 で配置されるとその場で落ちる。
/// 理由と「例外を握りつぶしても直らない」ことは <see cref="WebViewArrangePolicy"/> に記録した。
/// ここでは配置サイズを 1px 以上に保ち、0 の <c>SizeChanged</c> を内部へ届かせない。
/// 実際の表示領域が 0 の場面（隠したペイン・幅 0 の列）では見えないままなので見た目への影響は無い。</para>
/// </summary>
public sealed class LoomoWebView2 : WebView2CompositionControl
{
    public LoomoWebView2()
    {
        // 生成プロパティを渡さない呼び元（Diff の描画・Viewer・切り離しの複製など）も、ブラウザペインと同じ共有
        // プロファイル・同じ引数で作る。プロファイルが分かれていると、両方を使った時点で WebView2 のブラウザ・GPU
        // プロセスの組が2つ立ち、private で約130MB余計にかかっていた（以前は引数なしの別フォルダー WebView2-plain）。
        // 同じフォルダーに入る全員が同一引数である必要があるので、条件は WebViewEnvironment の1か所から取る。
        CreationProperties = Services.WebViewEnvironment.CreateProperties();
        DefaultBackgroundColor = Services.WebPageCanvas.Dark;
        // ローカルファイルをパスだけで開く口（https://file.loomo/C:/…）は、どの WebView2 にも同じに付ける。
        // 初期化完了は EnsureCoreWebView2Async の待ちが明ける前・Source への最初の遷移より前に届く。
        CoreWebView2InitializationCompleted += (_, e) =>
        {
            if (e.IsSuccess && this.TryCore() is { } core) {
                Services.LocalFileServer.Attach(core);
                Services.Browser.BrowserConsoleWatch.Attach(core);   // ページのエラーを読む道具のため（§45.5）
                // 新しいページの中身が届いた時点（描かれる前）で、そのページに合う地の色へ替える。
                core.ContentLoading += (_, _) => DefaultBackgroundColor = Services.WebPageCanvas.For(core.Source);
                ApplyMemoryTarget();
            }
        };
        IsVisibleChanged += (_, _) => ApplyMemoryTarget();
    }

    /// <summary>見えていない間（裏のブラウザタブ・畳んだペイン・別ワークスペースのタブ）は、WebView2 に
    /// メモリを控えめにするよう伝える。ページは止めない（スクリプトもタイマーも動いたまま）——描画プロセスが
    /// キャッシュなどを手放すだけで、見えれば元へ戻す。止める（TrySuspendAsync）と裏で動くページ（チャット・
    /// 通知）が黙るうえ、実測でメモリも減らなかったので使わない。ブラウザのタブは、裏に回って長くたったら
    /// ページごと閉じる（<c>BrowserTabSleepPolicy</c>、§21.5.5）。</summary>
    private void ApplyMemoryTarget()
    {
        if (this.TryCore() is not { } core)
            return;
        try {
            core.MemoryUsageTargetLevel = IsVisible
                ? CoreWebView2MemoryUsageTargetLevel.Normal
                : CoreWebView2MemoryUsageTargetLevel.Low;
        } catch {
            // 閉じかけ・ブラウザプロセスが落ちた直後は触れない。次に見えたときにまた揃う。
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var clamped = WebViewArrangePolicy.Clamp(finalSize);
        if (clamped != finalSize)
            LogClampedArrange(finalSize);
        return base.ArrangeOverride(clamped);
    }

    /// <summary>0 サイズで配置された経路を後から特定できるように、祖先のサイズを控えておく
    /// （<c>LOOMO_PANE_DEBUG=1</c> のときだけ。既定では何もしない）。クランプで落ちなくなった代わりに
    /// 「どのコンテナが 0 を渡したか」は見えなくなるので、その手掛かりだけ残す。
    /// 祖先の <c>ActualWidth/Height</c> は<b>ひとつ前のパスの値</b>（親の <c>RenderSize</c> は子の配置後に入る）
    /// なので、今まさに 0 になっている親を指すわけではない——経路の特定用と割り切る。</summary>
    private void LogClampedArrange(Size finalSize)
    {
        if (!PaneLayoutDebugLog.Enabled)
            return;
        var chain = new List<string>();
        for (DependencyObject? node = this; node is not null && chain.Count < 12; node = VisualTreeHelper.GetParent(node))
            if (node is FrameworkElement element)
                chain.Add($"{element.GetType().Name}{(string.IsNullOrEmpty(element.Name) ? "" : $"({element.Name})")}"
                    + $" {element.ActualWidth:0.#}x{element.ActualHeight:0.#}");
        PaneLayoutDebugLog.Log(
            $"WebView2 の配置を {finalSize.Width:0.##}x{finalSize.Height:0.##} からクランプ: {string.Join(" <- ", chain)}");
    }
}
