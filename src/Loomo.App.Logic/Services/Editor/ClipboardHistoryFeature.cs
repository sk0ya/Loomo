using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// クリップボードの履歴から貼り付ける（Rider の Paste from History・Ctrl+Shift+V）。Windows のクリップボードの変化
/// （WM_CLIPBOARDUPDATE）を受けて <see cref="ClipboardHistory"/> に溜める——エディタのヤンク（.vimrc の clipboard=unnamed）も、
/// ターミナル・ブラウザ・ほかのアプリでのコピーも入る。開くとコマンドパレットに新しい順で並び（右の欄に全文）、
/// Enter で前のエディタへ Vim の p と同じに貼る（改行で終わる中身は下の行に・Insert ではキャレットの位置に）。
/// </summary>
internal sealed class ClipboardHistoryFeature
{
    private const int WmClipboardUpdate = 0x031D;

    private readonly RoomTabs _tabs;
    private readonly IRoomPalette _palette;
    private readonly IRoomStatus _status;
    private readonly IRoomPanes _panes;
    private bool _attached;
    private int _retries;

    public ClipboardHistoryFeature(RoomTabs tabs, IRoomPalette palette, IRoomStatus status, IRoomPanes panes)
    {
        _tabs = tabs;
        _palette = palette;
        _status = status;
        _panes = panes;
    }

    public ClipboardHistory History { get; } = new();

    /// <summary>窓のハンドルができたら（OnSourceInitialized）クリップボードの変化を聞き始める。今の中身も 1 件目にする。</summary>
    public void Attach(Window window)
    {
        if (_attached) return;
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || HwndSource.FromHwnd(hwnd) is not { } source) return;
        source.AddHook(Hook);
        _attached = AddClipboardFormatListener(hwnd);
        Capture();
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmClipboardUpdate)
        {
            _retries = 0;
            Capture();
        }
        return IntPtr.Zero;
    }

    /// <summary>クリップボードの文字を読む。ほかのアプリが開いている最中は読めない（COMException）ので、少し待って 3 回まで試す。</summary>
    private void Capture()
    {
        try
        {
            if (Clipboard.ContainsText())
                History.Add(Clipboard.GetText());
        }
        catch (ExternalException) when (_retries < 3)
        {
            _retries++;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            timer.Tick += (_, _) => { timer.Stop(); Capture(); };
            timer.Start();
        }
        catch (ExternalException)
        {
            // 読めないまま：その 1 件は溜めない（履歴が欠けるだけで、貼り付けそのものは邪魔しない）
        }
    }

    /// <summary>履歴をコマンドパレットに出す。</summary>
    public void Open()
    {
        var items = History.Items;
        if (items.Count == 0)
        {
            _status.Show("クリップボードの履歴はまだありません（コピーした文字がここに溜まります）。");
            return;
        }
        var commands = items
            .Select((text, i) => new PaletteCommand("クリップボード", ClipboardHistory.Summary(text), () => Paste(text),
                Shortcut: i == 0 ? "いまのクリップボード" : null)
            {
                Detail = ClipboardHistory.Preview(text),
                MatchTitleOnly = true,
            })
            .ToList();
        _palette.ShowList(commands);
    }

    private void Paste(string text)
    {
        if (_tabs.ActiveEditor is { IsRealized: true } tab)
        {
            tab.Control.PutText(text);
            // 貼ったらそのまま打ち続けられるよう、焦点をエディタへ戻す（パレットが閉じ終えてから）。
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, () => _panes.Focus(PaneKind.Editor));
        }
        else
            _status.Show("貼り付けるエディタがありません。エディタでファイルを開いてから選んでください。");
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);
}
