namespace sk0ya.Loomo.App.Services;

/// <summary>箱の面に、上に重ねた部屋の写し（DWM のサムネイル）を敷く。タスクビュー・Alt+Tab・タスクバーの縮小画像は箱の窓だけを
/// 写すので、敷いておかないと帯の下が空の窓に見える。ふだんは部屋の真下に隠れている。</summary>
internal sealed class BoxMirror : IDisposable
{
    private readonly Dictionary<IntPtr, IntPtr> _thumbnails = [];

    public void Show(IntPtr box, IReadOnlyList<(IntPtr Window, ScreenRect At)> rooms)
    {
        foreach (var gone in _thumbnails.Keys.Except(rooms.Select(r => r.Window)).ToList())
        {
            _ = DwmUnregisterThumbnail(_thumbnails[gone]);
            _thumbnails.Remove(gone);
        }
        var origin = new Point();
        ClientToScreen(box, ref origin);
        foreach (var (window, at) in rooms)
        {
            if (!_thumbnails.TryGetValue(window, out var thumbnail))
            {
                if (DwmRegisterThumbnail(box, window, out thumbnail) != 0)
                    continue;
                _thumbnails[window] = thumbnail;
            }
            var properties = new Properties
            {
                Flags = 0x1 | 0x4 | 0x8,   // 置き場所・濃さ・見せるか
                Left = at.Left - origin.X, Top = at.Top - origin.Y, Right = at.Right - origin.X, Bottom = at.Bottom - origin.Y,
                Opacity = 255, Visible = 1,
            };
            _ = DwmUpdateThumbnailProperties(thumbnail, ref properties);
        }
    }

    public void Dispose() => Clear();

    public void Clear()
    {
        foreach (var thumbnail in _thumbnails.Values)
            _ = DwmUnregisterThumbnail(thumbnail);
        _thumbnails.Clear();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Properties
    {
        public uint Flags;
        public int Left, Top, Right, Bottom;
        public int SourceLeft, SourceTop, SourceRight, SourceBottom;
        public byte Opacity;
        public int Visible;
        public int SourceClientAreaOnly;
    }

    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("dwmapi.dll")] private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    [DllImport("dwmapi.dll")] private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref Properties properties);
}
