using sk0ya.Loomo.App.Input;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// キーの一覧（<see cref="CommandCatalog"/>）にあるのにパレットの手書きの一覧に無い操作を、パレットへ足す（§24.2）。
/// カタログは「パレット・設定・キーバインドへ自動的に載る」と言いながら、パレットだけ手書きで、ペインのズーム・分割・
/// 配置の回転・次の問題・ブラウザの戻る など約 30 件がキーでしか引けなかった。手書きの一覧に同じ ID があればそちらを
/// 使い（状態に合わせた題名・出す条件を持っているので）、無いものだけをカタログの題名で後ろへ足す。
/// </summary>
public static class PaletteCatalogCommands
{
    /// <summary>パレットに載せないもの。パレットの中で使うキー・押したまま巡るキー・連打で伸縮するモード・
    /// 「〇〇へ」の行（ペインを開く・表示モード）で既に引けるもの。</summary>
    public static bool IsPaletteWorthy(string id)
        => !(id.StartsWith("palette.", StringComparison.Ordinal)
             || id.StartsWith("tab.switchRecent", StringComparison.Ordinal)
             || id.StartsWith("tab.goto", StringComparison.Ordinal)
             || id.StartsWith("pane.resize.", StringComparison.Ordinal)
             || id is "pane.files" or "pane.harness" or "pane.terminalSupport" or "pane.viewer"
                 or "pane.browserSupport" or "pane.grabble" or "mode.toggle");

    /// <summary>
    /// <paramref name="listed"/>（手書きの一覧）に無いカタログの操作を、パレットの行にして返す。
    /// <paramref name="actionFor"/> が実体を持たない ID と、<paramref name="available"/> が「いまは効かない」と言う ID は出さない
    /// （ブラウザのタブが無いのに「戻る」を出さない）。
    /// </summary>
    public static IEnumerable<PaletteCommand> Missing(
        IEnumerable<CommandDescriptor> catalog,
        IEnumerable<PaletteCommand> listed,
        Func<string, Action?> actionFor,
        Func<string, bool> available,
        Func<string, string?> shortcutFor)
    {
        var listedIds = listed.Select(c => c.Id).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var descriptor in catalog)
        {
            if (listedIds.Contains(descriptor.Id) || !IsPaletteWorthy(descriptor.Id) || !available(descriptor.Id))
                continue;
            if (actionFor(descriptor.Id) is not { } action)
                continue;
            yield return new PaletteCommand(descriptor.Category, descriptor.Title, action, shortcutFor(descriptor.Id), descriptor.Id);
        }
    }
}
