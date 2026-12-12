using sk0ya.Loomo.App.Input;

namespace sk0ya.Loomo.App.Services;

/// <summary>言語サーバーの汎用操作（<see cref="LspEditorCommandCatalog"/>）をエディタへ渡す。
/// 右クリック・コマンドパレット・キーボードが同じ ID からここへ入る。</summary>
internal static class LspEditorCommands
{
    public static void Execute(string id, VimEditorControl control)
    {
        if (LspEditorCommandCatalog.NativeEditorCommandFor(id) is { } nativeCommand)
        {
            control.ExecuteCommand(nativeCommand);
            return;
        }
        _ = id switch
        {
            LspEditorCommandCatalog.GoToDefinition => control.GoToDefinitionAsync(),
            LspEditorCommandCatalog.PeekDefinition => control.PeekDefinitionAsync(),
            LspEditorCommandCatalog.GoToImplementation => control.GoToImplementationAsync(),
            LspEditorCommandCatalog.GoToTypeDefinition => control.GoToTypeDefinitionAsync(),
            LspEditorCommandCatalog.GoToDeclaration => control.GoToDeclarationAsync(),
            LspEditorCommandCatalog.FindReferences => control.FindReferencesAsync(),
            _ => Task.CompletedTask,
        };
    }
}
