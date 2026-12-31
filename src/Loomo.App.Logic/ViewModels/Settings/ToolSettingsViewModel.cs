using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>拡張子ごとに外のプログラムを割り当てる設定（言語サーバー・整形）の共通部分：追加の欄・結果の文・読み直し。</summary>
public abstract partial class ToolSettingsViewModel : ObservableObject
{
    [ObservableProperty] private string _status = "";

    // 新規追加フォーム。
    [ObservableProperty] private string _newExtension = "";
    [ObservableProperty] private string _newExecutable = "";
    [ObservableProperty] private string _newArgs = "";

    /// <summary>設定オーバーレイを開いたとき（およびインストール・変更後）に呼ぶ。一覧と導入状況を取り直す。</summary>
    public abstract void Refresh();

    /// <summary>入力が足りないときに見せる例（「.zig / zls」）。</summary>
    protected abstract string Example { get; }

    /// <summary>割り当てを足して、結果の文を返す。</summary>
    protected abstract string AddOrUpdate(string extension, string executable, string[] args);

    /// <summary>行の操作が済んだ：文を出して一覧を取り直す。</summary>
    internal void Done(string message)
    {
        Status = message;
        Refresh();
    }

    [RelayCommand]
    private void RefreshStatus() => Done("導入状況を更新しました。");

    [RelayCommand]
    private void Add()
    {
        var ext = NewExtension.Trim();
        var exe = NewExecutable.Trim();
        if (ext.Length == 0 || exe.Length == 0)
        {
            Status = $"拡張子と実行ファイルを入力してください（例: {Example}）。";
            return;
        }
        var message = AddOrUpdate(ext, exe, NewArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        NewExtension = NewExecutable = NewArgs = "";
        Done(message);
    }
}

/// <summary>その一覧の1行の共通部分：導入状況・インストール・手順を開く。</summary>
public abstract partial class ToolRowViewModel(ToolSettingsViewModel owner, string displayName, string executable, string[] args,
    bool installed, string? installWith, string? docsUrl, Func<string, bool> runInstall) : ObservableObject
{
    public string DisplayName => displayName;
    public string Executable => executable;
    public string CommandText => args.Length > 0 ? $"{executable} {string.Join(' ', args)}" : executable;
    public bool Installed => installed;

    /// <summary>インストールボタンを出すか（未導入・コマンドが判っている）。</summary>
    public virtual bool CanInstall => !installed && installWith is not null;

    /// <summary>導入手順URLがあるか。</summary>
    public bool HasDocs => docsUrl is not null;

    protected void Say(string message) => owner.Status = message;
    protected void Done(string message) => owner.Done(message);

    [RelayCommand]
    private void Install()
    {
        if (installWith is null) return;
        Say(runInstall(installWith)
            ? $"{displayName} のインストールを開始しました（ターミナルを確認。完了後に「状況を更新」）。"
            : "可視ターミナルが見つかりません。ターミナルを開いてから再度お試しください。");
    }

    [RelayCommand]
    private void OpenDocs()
    {
        if (docsUrl is null) return;
        try { Process.Start(new ProcessStartInfo(docsUrl) { UseShellExecute = true }); }
        catch { /* 既定ブラウザが開けない環境では無視 */ }
    }
}
