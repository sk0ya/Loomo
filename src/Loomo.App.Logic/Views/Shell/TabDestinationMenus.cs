using System.IO;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>タブの右クリックの「他の Loomo で開く」「ほかのワークツリーで」の子メニュー。
/// TABS の行とペインのヘッダーのタブで同じものを出す。部屋もワークツリーも増減するので、開くたびに作り直す。</summary>
internal static class TabDestinationMenus
{
    /// <summary>問い合わせ中の仮置き。</summary>
    public const string SearchingHeader = "探しています…";

    // 開くたびに増える番号。閉じて開き直したら、前の問い合わせの結果は捨てる（同時に開く子メニューは 1 つ）。
    private static int _probe;

    public static async Task FillOtherRoomsAsync(MenuItem menu, TabEntryViewModel tab)
    {
        var probe = ++_probe;
        if (menu.Items.Count != 1 || menu.Items[0] is not MenuItem { IsEnabled: false } placeholder)
        {
            menu.Items.Clear();
            placeholder = new MenuItem { IsEnabled = false };
            menu.Items.Add(placeholder);
        }
        placeholder.Header = SearchingHeader;

        // プロセスの列挙は同期で重いことがあるので、最初から UI スレッドの外で。
        var instances = OtherRoomOpen.Order(await Task.Run(InstanceRelayClient.ProbeRoomsAsync));
        if (probe != _probe || !menu.IsSubmenuOpen)
            return;   // 待っている間に閉じられた・開き直された

        menu.Items.Clear();
        if (instances.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "起動中の他の Loomo はありません", IsEnabled = false });
            return;
        }
        var labels = OtherRoomOpen.Labels(instances);
        for (var i = 0; i < instances.Count; i++)
        {
            var instance = instances[i];
            var item = new MenuItem
            {
                Header = labels[i],
                ToolTip = instance.Folders.Count == 0 ? null : string.Join("\n", instance.Folders),
            };
            item.Click += (_, _) => _ = SendToOtherRoomAsync(tab, instance.ProcessId);
            menu.Items.Add(item);
        }
        // 受け手はディスクから読むので、保存していない変更は渡らない。
        if (tab.IsModified)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "未保存の変更は渡りません（保存済みの内容で開きます）", IsEnabled = false });
        }
    }

    /// <summary>相手の版にそのファイルが無ければ、行を残して「無い」と書く（黙って消すと、一覧から外れたのか無いのかが分からない）。</summary>
    public static async Task FillWorktreesAsync(MenuItem menu, TabEntryViewModel tab, TabsViewModel vm)
    {
        if (tab.FilePath is not { } path)
            return;
        var probe = ++_probe;
        menu.Items.Clear();
        menu.Items.Add(new MenuItem { Header = SearchingHeader, IsEnabled = false });
        var counterparts = vm.WorktreeCounterpartsFor is { } lookup ? await lookup(path) : [];
        if (probe != _probe || !menu.IsSubmenuOpen)
            return;   // 待っている間に閉じられた・開き直された
        menu.Items.Clear();
        if (counterparts.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "ほかのワークツリーはありません", IsEnabled = false });
            return;
        }
        foreach (var target in counterparts)
        {
            if (!target.Exists)
            {
                menu.Items.Add(new MenuItem { Header = $"{target.Label} — このファイルはありません", IsEnabled = false, ToolTip = target.FilePath });
                continue;
            }
            var row = new MenuItem { Header = target.Label, ToolTip = target.FilePath };
            row.Items.Add(Action("この部屋で開く", WorktreeCounterpartAction.OpenHere));
            row.Items.Add(Action("差分で比べる", WorktreeCounterpartAction.Compare));
            row.Items.Add(Action("その部屋へ移って開く", WorktreeCounterpartAction.OpenInRoom));
            menu.Items.Add(row);

            MenuItem Action(string header, WorktreeCounterpartAction action)
            {
                var item = new MenuItem { Header = header };
                item.Click += (_, _) => vm.RequestWorktreeCounterpart(tab, target, action);
                return item;
            }
        }
    }

    // 渡す中身はクリックした時点のもの（問い合わせを待つ間にナビゲーションや名前を付けて保存で変わりうる）。
    // 消えたファイルは受け手の窓でしか知らせられないので、こちらで先に確かめる。
    private static async Task SendToOtherRoomAsync(TabEntryViewModel tab, int processId)
    {
        if (OtherRoomOpen.RequestFor(tab.FilePath, tab.BrowserUrl) is not { } request)
            return;
        if (request.Files.FirstOrDefault(f => !File.Exists(f)) is { } missing)
        {
            ToastService.Error($"ファイルが見つかりません: {Path.GetFileName(missing)}");
            return;
        }
        if (!await InstanceRelayClient.OpenAsync(processId, request))
            ToastService.Error("他の Loomo に渡せませんでした（終了したか、応答がありません）");
    }
}
