namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: クリップボードの履歴から貼り付ける（Ctrl+Shift+V・§36.11）。本体は <see cref="ClipboardHistoryFeature"/>。</summary>
public partial class ShellWindow {
    private ClipboardHistoryFeature? _clipboardHistory;
    private ClipboardHistoryFeature PasteHistory => _clipboardHistory ??= new ClipboardHistoryFeature(_tabs, this, this, this);
}
