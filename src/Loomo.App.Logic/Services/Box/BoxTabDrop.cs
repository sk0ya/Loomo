using System.IO;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>帯のタブを掴んで離したとき、何が起きるか。</summary>
internal enum BoxTabDropKind { None, Reorder, TileLeft, TileRight, OtherBox, NewWindow }

/// <summary>帯のタブのドラッグの決まり（画面に依存しない）。座標は物理ピクセル。</summary>
internal static class BoxTabDrop
{
    /// <summary>帯の上下に少し外れても、まだ並べ替えのつもりとみなす幅。</summary>
    private const int BarMargin = 12;

    /// <param name="split">左右の境目（並べたときの左の幅で決まる）。</param>
    /// <param name="overOther">カーソルの下に、別の Loomo の窓が見えている。</param>
    public static BoxTabDropKind Decide(int x, int y, ScreenRect bar, ScreenRect body, int split, int rooms, Func<bool> overOther)
    {
        if (x >= bar.Left && x < bar.Right && y >= bar.Top - BarMargin && y < bar.Bottom + BarMargin)
            return BoxTabDropKind.Reorder;
        if (x >= body.Left && x < body.Right && y >= body.Top && y < body.Bottom)
            return rooms < 2 ? BoxTabDropKind.None : x < split ? BoxTabDropKind.TileLeft : BoxTabDropKind.TileRight;
        return overOther() ? BoxTabDropKind.OtherBox : rooms < 2 ? BoxTabDropKind.None : BoxTabDropKind.NewWindow;
    }

    /// <summary>離したら何が起きるか。</summary>
    public static string Hint(BoxTabDropKind kind) => kind switch
    {
        BoxTabDropKind.TileLeft => "左に並べる",
        BoxTabDropKind.TileRight => "右に並べる",
        BoxTabDropKind.OtherBox => "このウィンドウへ移す",
        BoxTabDropKind.NewWindow => "新しいウィンドウで開く",
        _ => "",
    };

    /// <summary>離した場所に開く窓の矩形。タブがカーソルの下に来る位置で、モニタからはみ出さない。</summary>
    public static ScreenRect WindowAt(int x, int y, int width, int height, ScreenRect area)
    {
        width = Math.Min(width, area.Right - area.Left);
        height = Math.Min(height, area.Bottom - area.Top);
        var left = Math.Clamp(x - 60, area.Left, area.Right - width);
        var top = Math.Clamp(y - 18, area.Top, area.Bottom - height);
        return new ScreenRect(left, top, left + width, top + height);
    }
}

/// <summary>同じ実行ファイルで動いている、ほかの Loomo の窓（箱）。</summary>
internal static class BoxNeighbours
{
    public static IReadOnlyList<(int ProcessId, string Title)> All()
    {
        var found = new List<(int, string)>();
        foreach (var process in Process.GetProcessesByName(LoomoExecutables.App))
            using (process)
                try
                {
                    // 開発版と普段使いはデータの置き場が違うので、互いに渡さない。
                    if (process.Id != Environment.ProcessId && process.MainWindowHandle != IntPtr.Zero
                        && string.Equals(process.MainModule?.FileName, LoomoExecutables.AppPath, StringComparison.OrdinalIgnoreCase))
                        found.Add((process.Id, process.MainWindowTitle));
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // 終わりかけ・別の権限のもの。
                }
        return found;
    }

    /// <summary>その窓のプロセスが属する箱（箱そのものか、箱が起こした部屋）。</summary>
    public static int? BoxOf(int process, IReadOnlyCollection<int> boxes)
    {
        if (boxes.Contains(process))
            return process;
        try
        {
            return ClaudeLiveSessions.SnapshotParents().TryGetValue(process, out var parent) && boxes.Contains(parent.Parent) ? parent.Parent : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }
}
