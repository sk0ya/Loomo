using sk0ya.Loomo.App.Input;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// パレットの行から、その操作のキーを決める（§24.126）。Obsidian 1.16.2 の「コマンドの行のメニューからそのキーの設定へ」と、
/// Wox v2.5.4 の「よく使うのにキーの無いものへ、空いているキーを 3 つまで勧める」。行で Ctrl+Enter（右クリック）を押すと、
/// パレットの中で空いているキーから選べる。決めたキーはキーボードショートカットの設定と同じ所（<see cref="KeybindingService"/>）に入る。
/// </summary>
public static class PaletteKeyAssignment
{
    /// <summary>キーの無い操作を、パレットから何回実行したら勧めるか。</summary>
    public const int SuggestAfterRuns = 5;

    /// <summary>右の欄に添える案内（純粋）。null＝この行にはキーを割り当てられない。空＝案内は Ctrl+Enter だけ。</summary>
    public static string? Note(PaletteCommand command, bool canBind, int runCount, IReadOnlyList<KeySequence> freeKeys)
    {
        if (!canBind)
            return null;
        if (!string.IsNullOrEmpty(command.Shortcut) || runCount < SuggestAfterRuns || freeKeys.Count == 0)
            return "";
        return $"パレットから {runCount} 回実行しています。キーを付けるなら、空いているのは {string.Join("・", freeKeys.Select(k => k.Format()))}";
    }

    /// <summary>選ぶ一覧の行（実行の中身は <paramref name="assign"/>・<paramref name="openSettings"/> に任せる）。</summary>
    public static List<PaletteCommand> Choices(
        PaletteCommand command, IReadOnlyList<KeySequence> freeKeys,
        Action<KeySequence?> assign, Action openSettings)
    {
        const string category = "キーを割り当てる";
        var hasKey = !string.IsNullOrEmpty(command.Shortcut);
        var rows = new List<PaletteCommand>();
        foreach (var key in freeKeys)
        {
            var text = key.Format();
            rows.Add(new PaletteCommand(category, hasKey ? $"{text} に替える" : $"{text} を割り当てる", () => assign(key))
            {
                Detail = $"「{command.Title}」に {text} を割り当てます。{text} はいまどの操作にも割り当たっていません。"
                    + (hasKey ? $"{Environment.NewLine}いまのキー {command.Shortcut} は外れます。" : "")
                    + $"{Environment.NewLine}{Environment.NewLine}あとでキーボードショートカットの設定で変えられます。",
            });
        }
        if (hasKey)
            rows.Add(new PaletteCommand(category, $"いまのキー {command.Shortcut} を外す", () => assign(null))
            {
                Detail = $"「{command.Title}」のキー {command.Shortcut} を外します。パレットからはこれまでどおり実行できます。",
            });
        rows.Add(new PaletteCommand(category, "キーボードショートカットの設定で決める…", openSettings)
        {
            Detail = $"キーボードショートカットの設定を「{command.Title}」で絞って開きます。好きなキーを押して決められます。",
        });
        return rows;
    }
}
