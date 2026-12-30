using System;
using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>コマンドパレットの「カラーテーマを選ぶ」（2026-12-23）。行を動かすだけで部屋全体がそのテーマに変わり（試着）、
/// Enter で決めて保存、Esc で開く前のテーマへ戻る。打てば絞り込める（「light」「nord」）。
/// 設定の外観を開いてコンボボックスを開き直す手間なしに、色を軽く試すための入口。</summary>
internal sealed class ThemePickerFeature(CommandPaletteController palette, AppearanceViewModel appearance)
{
    public void Open()
    {
        var before = appearance.CaptureThemeSet();
        var choices = appearance.Themes;
        var items = new List<PaletteCommand>(choices.Count);
        var current = -1;
        for (var i = 0; i < choices.Count; i++)
        {
            var choice = choices[i];
            if (ReferenceEquals(choice, before.App)) current = i;
            items.Add(new PaletteCommand(Group(choice), choice.Name, () => appearance.CommitThemeSet(choice))
            {
                Badge = ReferenceEquals(choice, before.App) ? "いまのテーマ" : null,
                Detail = "↑↓ で試す・Enter で決める・Esc で元のテーマへ戻す",
                Keywords = $"{choice.Key} {(choice.IsLight ? "light 明色" : "dark 暗色")}",
            });
        }
        // PaletteCommand は record で、表示時に TitleMatch が書き換わる＝値の等価・ハッシュが動くので、行の実体で引く。
        var byTitle = new Dictionary<PaletteCommand, AppearanceViewModel.PresetSwatch>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < items.Count; i++) byTitle[items[i]] = choices[i];
        palette.ShowChoice(items,
            onDismissed: () => appearance.RestoreThemeSet(before),
            onHighlighted: command => { if (byTitle.TryGetValue(command, out var c)) appearance.TryThemeSet(c); },
            selectedIndex: current);
    }

    private static string Group(AppearanceViewModel.PresetSwatch choice) =>
        UserThemes.IsUserKey(choice.Key) ? "自分のテーマ" : choice.IsLight ? "明色" : "暗色";
}
