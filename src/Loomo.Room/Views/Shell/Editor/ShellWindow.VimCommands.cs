namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: エディタの Vim のコマンドモード（Ex）が部屋へ頼むことの受け口（<see cref="VimRoomCommands"/>）を組み立てる。</summary>
public partial class ShellWindow {
    private VimRoomCommands? _vimCommands;
    private VimRoomCommands VimCommands => _vimCommands ??= new VimRoomCommands(
        _workspace, _vm.SearchPanel, _paneActivity.IsTerminalBusy, PaneHost, this, this, this, this, this, this);
}
