using CommunityToolkit.Mvvm.ComponentModel;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>操作の「実行中」と「どうなったか」を 1 行で見せる画面の土台。</summary>
public abstract partial class OperationViewModel : ObservableObject
{
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private bool _statusIsError;

    protected void SetStatus(string message, bool isError = false)
    {
        StatusIsError = isError;
        StatusMessage = message;
    }

    /// <summary>結果を見せて、うまくいったかを返す。</summary>
    protected bool Show(GitCommandResult result)
    {
        SetStatus(result.Success ? result.Note ?? "" : result.ShortMessage, !result.Success);
        return result.Success;
    }
}
