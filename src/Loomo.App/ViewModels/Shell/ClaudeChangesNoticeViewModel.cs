using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// ターミナルの札（§15.4）：そのタブの Claude がファイルを変えたターンを終えたら、ターミナルの右上に
/// 「Claude が変更しました … 差分を見る」を出す。押すと、この会話で Claude がしたこと（最初に作ったコミットの前から作業中まで）を
/// Diff に出す。札はタブごとに 1 枚（新しいターンの札が前の札に置き換わる）で、前に出ているタブの札だけを見せる。
/// 次の頼みごとを送る・閉じる・差分を見るで消える。フォーカスは取らない。UI スレッド専用。
/// </summary>
public sealed partial class ClaudeChangesNoticeViewModel : ObservableObject
{
    private sealed record Notice(string Message, string Detail, ClaudeWorkScope Scope);

    private readonly Dictionary<Guid, Notice> _byTab = new();
    private Guid? _activeTab;

    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _detail = "";

    /// <summary>「差分を見る」：この範囲を Diff に出してほしい。</summary>
    public event Action<ClaudeWorkScope>? ShowRequested;

    /// <summary>タブの札を置く（同じタブの前の札は置き換わる）。</summary>
    public void Post(Guid tab, ClaudeWorkScope scope, int changedFiles)
    {
        var where = scope.IsWorktree ? $"ワークツリー {scope.Label}" : scope.Label;
        var message = changedFiles > 0
            ? $"Claude が {changedFiles} ファイルを変更しました（{where}）"
            : $"Claude が変更しました（{where}）";
        var detail = scope.CommitCount > 0
            ? $"この会話のコミット {scope.CommitCount} 件と作業中の変更"
            : "作業中の変更（まだコミットしていません）";
        _byTab[tab] = new Notice(message, detail, scope);
        Refresh();
    }

    /// <summary>そのタブの札を消す（次の頼みごとを送った・タブを閉じた）。</summary>
    public void Dismiss(Guid tab)
    {
        if (_byTab.Remove(tab))
            Refresh();
    }

    /// <summary>前に出ているタブが替わった。</summary>
    public void ShowFor(Guid? tab)
    {
        _activeTab = tab;
        Refresh();
    }

    [RelayCommand]
    private void ShowChanges()
    {
        if (_activeTab is not { } tab || !_byTab.Remove(tab, out var notice))
            return;
        Refresh();
        ShowRequested?.Invoke(notice.Scope);
    }

    [RelayCommand]
    private void Close()
    {
        if (_activeTab is { } tab)
            Dismiss(tab);
    }

    private void Refresh()
    {
        var notice = _activeTab is { } tab && _byTab.TryGetValue(tab, out var found) ? found : null;
        Message = notice?.Message ?? "";
        Detail = notice?.Detail ?? "";
        IsVisible = notice is not null;
    }
}
