using System.Runtime.InteropServices;

namespace sk0ya.Loomo.App.Services;

/// <summary>クリップボードを 1 回読んだ結果。<see cref="Busy"/> はほかのアプリが開いていて読めなかった。</summary>
internal readonly record struct ClipboardRead(bool Busy, string? Text);

/// <summary>
/// クリップボードの文字を、UI スレッドを止めずに読む。WPF の <c>Clipboard</c> は、ほかのアプリが開いている間
/// 呼び出したスレッドで 1 秒ほど試し直して待つので（2026-12-30 の記録で 1 回約 1 秒が続けて 3 回）、裏のスレッドで Win32 から直に読む。
/// 読んでいる間にまた変わったら、読み終えてから読み直す。
/// </summary>
internal sealed class ClipboardTextCapture(Func<ClipboardRead> read, Action<string> captured, TimeSpan? retryDelay = null)
{
    private const int Attempts = 30;   // 約 3 秒。長くつかむアプリ（リモート接続など）のぶんも取りこぼさない
    private readonly TimeSpan _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(100);
    private bool _reading;
    private bool _changedAgain;

    /// <summary>読み始める（UI スレッドから呼ぶ）。読めた文字は同じスレッドで渡す。何度試しても読めなければ、その 1 件は渡さない。</summary>
    public async Task CaptureAsync()
    {
        if (_reading)
        {
            _changedAgain = true;
            return;
        }
        _reading = true;
        try
        {
            do
            {
                _changedAgain = false;
                for (var attempt = 1; attempt <= Attempts; attempt++)
                {
                    var result = await Task.Run(read);
                    if (!result.Busy)
                    {
                        if (result.Text is { } text) captured(text);
                        break;
                    }
                    if (attempt < Attempts) await Task.Delay(_retryDelay);
                }
            }
            while (_changedAgain);
        }
        finally { _reading = false; }
    }

    /// <summary>いまのクリップボードの文字を 1 回だけ読む（待たない）。履歴に入らない長さのものは写さない。</summary>
    public static ClipboardRead ReadOnce()
    {
        if (!IsClipboardFormatAvailable(CfUnicodeText)) return new(false, null);
        if (!OpenClipboard(IntPtr.Zero)) return new(true, null);
        try
        {
            var handle = GetClipboardData(CfUnicodeText);
            if (handle == IntPtr.Zero) return new(false, null);
            var pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero) return new(false, null);
            try
            {
                var capacity = (long)GlobalSize(handle) / sizeof(char);
                var length = 0;
                while (length < capacity && length <= ClipboardHistory.MaxLength
                       && Marshal.ReadInt16(pointer, length * sizeof(char)) != 0)
                    length++;
                return new(false, length > ClipboardHistory.MaxLength ? null : Marshal.PtrToStringUni(pointer, length));
            }
            finally { GlobalUnlock(handle); }
        }
        finally { CloseClipboard(); }
    }

    private const uint CfUnicodeText = 13;

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr handle);
}
