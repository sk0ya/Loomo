using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>アクション選択コンボボックスの選択肢1件（表示ラベル付き）。</summary>
public sealed record RebaseActionOption(RebaseAction Action, string Label);

/// <summary>インタラクティブリベースダイアログの1行分の編集状態。</summary>
public sealed partial class RebaseRowVm : ObservableObject
{
    public static readonly IReadOnlyList<RebaseActionOption> AllActionOptions = new[]
    {
        new RebaseActionOption(RebaseAction.Pick, "Pick（採用）"),
        new RebaseActionOption(RebaseAction.Reword, "Reword（メッセージ修正）"),
        new RebaseActionOption(RebaseAction.Edit, "Edit（一時停止）"),
        new RebaseActionOption(RebaseAction.Squash, "Squash（前と結合・メッセージ統合）"),
        new RebaseActionOption(RebaseAction.Fixup, "Fixup（前と結合・メッセージ破棄）"),
        new RebaseActionOption(RebaseAction.Drop, "Drop（除外）"),
    };

    public RebaseRowVm(RebasePlanEntry entry)
    {
        Hash = entry.Hash;
        ShortHash = entry.ShortHash;
        Subject = entry.Subject;
        _action = entry.Action;
    }

    public string Hash { get; }
    public string ShortHash { get; }
    public string Subject { get; }

    /// <summary>ComboBox の ItemsSource（インスタンスプロパティとしてバインド可能にする）。</summary>
    public IReadOnlyList<RebaseActionOption> ActionOptions => AllActionOptions;

    [ObservableProperty] private RebaseAction _action;

    /// <summary>Reword 選択時の新しいメッセージ（未入力なら null）。</summary>
    public string? Message { get; set; }

    internal RebasePlanEdit ToEdit() => new(Hash, ShortHash, Subject, Action, Message);

    public RebasePlanEntry ToEntry() => InteractiveRebasePlanPolicy.ToEntry(ToEdit());
}
