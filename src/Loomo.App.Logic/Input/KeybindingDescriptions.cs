namespace sk0ya.Loomo.App.Input;

/// <summary>コマンドに割り当てたキーの表記（メニューの右端・パレットの「ショートカット」）。</summary>
public static class KeybindingDescriptions
{
    /// <summary>そのコマンドの実効のキー（利用者の割当を優先）。割り当てが無ければ空文字。</summary>
    public static string Describe(this KeybindingService keybindings, string commandId)
        => keybindings.Effective.TryGetValue(commandId, out var sequence) ? sequence.ToString() : "";
}
