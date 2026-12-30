namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 言語サーバーの汎用操作（<see cref="LspEditorCommands"/>）を前に出ているエディタへ渡す。</summary>
public partial class ShellWindow
{
    /// <summary><paramref name="requested"/>（右クリックされたエディタ）を優先し、無ければ前に出ているエディタのタブ。</summary>
    private void ExecuteLspEditorCommand(string id, VimEditorControl? requested = null)
    {
        var control = requested ?? (_activeEditorTab is { IsRealized: true } tab ? tab.Control : null);
        if (control?.FilePath is { Length: > 0 })
            LspEditorCommands.Execute(id, control);
    }
}
