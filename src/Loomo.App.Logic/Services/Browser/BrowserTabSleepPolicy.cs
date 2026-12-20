namespace sk0ya.Loomo.App.Services;

/// <summary>見ていないブラウザのタブを休ませるか（ページを閉じてメモリを空け、次に開いたときに読み直す）の決まり。
/// <para>WebView2 のページは 1 枚ごとに描画プロセス（30〜55MB）と、本体の中の描画装置（約 17MB）を持ち続ける。
/// 凍らせる（<c>TrySuspendAsync</c>）・描画プロセスの数を絞る（<c>--renderer-process-limit</c>）はどちらも実測で
/// 減らなかったので、閉じるしかない（2026-12-20）。</para>
/// <para>守るものはタブの棚（<see cref="TabShelfFeature"/>）と同じ：見ているタブ・ピン留め・読み込み中・音を鳴らしている。
/// ダウンロードの途中は、閉じたページのダウンロードが止まらないように、どのタブも休ませない。</para></summary>
internal static class BrowserTabSleepPolicy
{
    /// <summary>設定で選べる長さ（分）。0 は休ませない。</summary>
    public static IReadOnlyList<BrowserTabSleepChoice> Choices { get; } =
    [
        new(0, "しない"),
        new(10, "10 分"),
        new(30, "30 分"),
        new(60, "1 時間"),
        new(120, "2 時間"),
    ];

    /// <summary>TABS の行に出す説明。</summary>
    public const string SleepingToolTip = "メモリを空けるため休ませています。開くと読み直します";

    public static bool ShouldSleep(BrowserTabSleepFacts tab, DateTime nowUtc, int minutes)
    {
        if (minutes <= 0)
            return false;
        if (!tab.IsRealized || tab.IsSleeping)
            return false;   // まだページが無い（復元したまま開いていない）・もう休んでいる
        if (tab.IsActive || tab.IsPinned || tab.IsLoading || tab.IsPlayingAudio || tab.DownloadsActive)
            return false;
        return nowUtc - tab.LastShownUtc >= TimeSpan.FromMinutes(minutes);
    }
}

/// <summary>休ませるかを決めるのに要る、タブのいまの様子。</summary>
internal readonly record struct BrowserTabSleepFacts(
    bool IsRealized,
    bool IsSleeping,
    bool IsActive,
    bool IsPinned,
    bool IsLoading,
    bool IsPlayingAudio,
    bool DownloadsActive,
    DateTime LastShownUtc);

/// <summary>設定の選択肢（分と表示名）。</summary>
public sealed record BrowserTabSleepChoice(int Minutes, string Name);
