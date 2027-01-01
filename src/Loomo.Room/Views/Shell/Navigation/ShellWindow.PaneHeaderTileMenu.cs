namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: ペインヘッダーの見出し（見ているタブ）の右クリックに足す、タイル表示の操作（§24.131）。
/// 並べる・足す・変えるは TABS の「タイル表示…」と同じ見本（<see cref="TabTileFeature"/>）を出し、確定するまで部屋に触らない。</summary>
public partial class ShellWindow {
    private void AddPaneHeaderTileItems(ContextMenu menu, TabEntryViewModel tab) {
        if (PaneOfTab(tab.Kind) is not { } pane)
            return;
        menu.Items.Add(new Separator());
        var members = TileGroups.MembersWith(pane, tab.Id)
            .Select(member => _vm.Tabs.AllTabs.FirstOrDefault(entry => entry.Id == member.Tab)).OfType<TabEntryViewModel>().ToList();
        if (members.Count == 0)
            AddTilePartnerMenu(menu, "タイル表示で並べる", [tab]);
        else {
            AddEditorFileItem(menu, "タイル表示の並びを変える…", () => StartTabTile(members));
            if (members.Count < TabTilePlan.MaxTabs)
                AddTilePartnerMenu(menu, "タイル表示に足す", members);
            else
                AddEditorFileItem(menu, $"タイル表示に足す（{TabTilePlan.MaxTabs} 個まで）", () => { }, enabled: false);
            if (members.Count > TabTilePlan.MinTabs)
                AddEditorFileItem(menu, "タイル表示から外す", () => TakeOutOfTile(pane, tab.Id));
        }
        if (IsTabTiled(tab))
            AddEditorFileItem(menu, "タイル表示をやめる", () => UntileTabs(pane, tab.Id));
    }

    /// <summary><paramref name="with"/> の隣に並べるタブを選ぶ子メニュー。並びは TABS と同じで、種別の間に線を引く。</summary>
    private void AddTilePartnerMenu(ContextMenu menu, string header, IReadOnlyList<TabEntryViewModel> with) {
        var partners = _vm.Tabs.AllTabs.Where(entry => PaneOfTab(entry.Kind) is not null && !with.Contains(entry)).ToList();
        var submenu = AddEditorFileSubmenu(menu, header);
        submenu.IsEnabled = partners.Count > 0;
        TabEntryKind? previous = null;
        foreach (var partner in partners) {
            if (previous is { } kind && kind != partner.Kind)
                submenu.Items.Add(new Separator());
            previous = partner.Kind;
            // 同じ名前のシェルが並んでも選べるよう、場所などの 2 行目も添える。
            var name = partner.HasTerminalSummary ? $"{partner.RowTitle} — {partner.AgentLabel}{partner.RowSummary}" : partner.RowTitle;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Image { Source = partner.Icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0) });
            row.Children.Add(new TextBlock { Text = name, MaxWidth = 360, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var item = new MenuItem { Header = row, ToolTip = partner.RowToolTip };
            System.Windows.Automation.AutomationProperties.SetName(item, name);
            item.Click += (_, _) => StartTabTile([.. with, partner]);
            submenu.Items.Add(item);
        }
    }

    private void TakeOutOfTile(PaneKind pane, Guid id) {
        TileGroups.TakeOut(pane, id);
        if (IsPaneMaterialized(pane))   // しまわれたときは、組の残りへ焦点が移る
            FocusPane(pane);
        SaveActiveWorkspaceSnapshot();
    }
}
