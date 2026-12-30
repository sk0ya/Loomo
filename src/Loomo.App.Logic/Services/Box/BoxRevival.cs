using System.IO;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 箱だけが落ちたときの戻り方。部屋は単独の窓にはならない（タスクバーに部屋を出さない）。残った部屋はシェルを常駐ホストに残して閉じ、
/// そのうちの 1 つが箱を起こし直す。箱は残してある並び（box.json）で部屋を開き直す。
/// </summary>
internal static class BoxRevival
{
    /// <summary>これより早く落ちた箱は起こし直さない（起こすたびに落ちる箱を起こし続けない）。</summary>
    internal static readonly TimeSpan MinimumLife = TimeSpan.FromSeconds(20);

    private static System.Threading.Mutex? _turn;

    /// <summary>箱の終わり方から、起こし直すか。ふつうに閉じた（0。サインアウト中も）なら起こさない。</summary>
    internal static bool ShouldRevive(int? exitCode, TimeSpan life) => exitCode != 0 && life >= MinimumLife;

    /// <summary>同じ箱に居た部屋のうち、起こす役を 1 つに決める。役はプロセスが終わるまで持つ。</summary>
    public static bool TryTakeTurn(int box)
    {
        var turn = new System.Threading.Mutex(false, $@"Local\sk0ya.Loomo.Revive.{box}", out var first);
        if (first)
            _turn = turn;
        else
            turn.Dispose();
        return first;
    }

    /// <summary>同じ箱に居たほかの部屋が閉じるのを待つ（同じシェルは先勝ちなので、残っていると新しい部屋が繋ぎ直せない・§34.5）。</summary>
    public static void WaitForSiblings(int box, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until && HasSiblings(box))
            Thread.Sleep(100);
    }

    private static bool HasSiblings(int box)
    {
        try
        {
            return ClaudeLiveSessions.SnapshotParents().Any(p => p.Value.Parent == box && p.Key != Environment.ProcessId
                && string.Equals(Path.GetFileNameWithoutExtension(p.Value.Name), LoomoExecutables.Room, StringComparison.OrdinalIgnoreCase));
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
