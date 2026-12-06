using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// DiffSessionViewModel の「この会話のファイル／すべて」のパート（§15.4）。ターミナルの札から Claude の変更を開くと、範囲は
/// リポジトリの作業中の状態まるごとなので、同じリポジトリでほかのタブの Claude や人の手が変えたファイルも入る。札が渡す
/// 「この会話のファイル」（<see cref="DiffOpenTarget.CommitScope.SessionFiles"/>）があるときだけ一覧の上に切り替えを出し、
/// まずこの会話のファイルだけを並べる。「すべて」で今までどおり全体。
/// </summary>
public sealed partial class DiffSessionViewModel
{
    /// <summary>一覧をこの会話のファイルだけにするか（切り替えがあるときだけ効く）。</summary>
    [ObservableProperty] private bool _onlySessionFiles = true;

    /// <summary>「すべて」側（切り替えのもう片方。true を書いたときだけ移る——ラジオの組と同じ扱い）。選んでいるほうを押し直して
    /// false が来たら、印を戻す（ToggleButton は自分で外れてしまう）。</summary>
    public bool IsAllScopeFiles
    {
        get => !OnlySessionFiles;
        set { if (value) OnlySessionFiles = false; else OnPropertyChanged(nameof(IsAllScopeFiles)); }
    }

    /// <summary>「この会話のファイル」側。</summary>
    public bool IsSessionFilesOnly
    {
        get => OnlySessionFiles;
        set { if (value) OnlySessionFiles = true; else OnPropertyChanged(nameof(IsSessionFilesOnly)); }
    }

    /// <summary>切り替えを出すか：札から Claude の変更を開いて、範囲を見ているあいだ。</summary>
    public bool HasSessionFileFilter => Source == DiffSource.Git && _scope?.SessionFiles is not null;

    private int _sessionFileCount;
    private int _scopeFileCount;

    public string SessionFilesLabel => $"この会話のファイル {_sessionFileCount}";
    public string AllScopeFilesLabel => $"すべて {_scopeFileCount}";

    private bool _settingOnlySessionFilesQuietly;

    /// <summary>開き直しで選択を戻す（読み直しは開く側がするので、ここでは読み直さない）。</summary>
    private void SetOnlySessionFilesQuietly(bool value)
    {
        _settingOnlySessionFilesQuietly = true;
        try { OnlySessionFiles = value; }
        finally { _settingOnlySessionFilesQuietly = false; }
    }

    partial void OnOnlySessionFilesChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAllScopeFiles));
        OnPropertyChanged(nameof(IsSessionFilesOnly));
        if (!_settingOnlySessionFilesQuietly && HasSessionFileFilter)
            _ = RefreshAsync(force: true);
    }

    private void NotifySessionFileFilter()
    {
        OnPropertyChanged(nameof(HasSessionFileFilter));
        OnPropertyChanged(nameof(SessionFilesLabel));
        OnPropertyChanged(nameof(AllScopeFilesLabel));
    }

    /// <summary>読んだ一覧を数え分け、「この会話のファイル」を選んでいれば絞る。切り替えが無ければそのまま。</summary>
    private DiffFileList ApplySessionFileFilter(DiffFileList result)
    {
        if (!HasSessionFileFilter || _scope is not { SessionFiles: { } mine } scope)
            return result;
        var kept = result.Items.Where(item => IsSessionFile(item, mine, scope.Root)).ToList();
        _scopeFileCount = result.Items.Count;
        _sessionFileCount = kept.Count;
        NotifySessionFileFilter();
        if (!OnlySessionFiles)
            return result;
        var others = result.Items.Count - kept.Count;
        return result with
        {
            Items = kept,
            EmptyMessage = kept.Count == 0 && others > 0
                ? $"この会話のファイルに変更はありません（ほかの変更 {others}）。「すべて」で見られます。"
                : result.EmptyMessage,
        };
    }

    /// <summary>一覧の項目がこの会話のファイルか。名前を変えたものは元の名前でも当てる。</summary>
    internal static bool IsSessionFile(DiffFileItem item, IReadOnlySet<string> sessionFiles, string root)
    {
        if (item.FullPath.Length > 0 && sessionFiles.Contains(NormalizeSessionPath(item.FullPath)))
            return true;
        return item.CommitFile?.OrigPath is { Length: > 0 } orig
               && sessionFiles.Contains(NormalizeSessionPath(Path.Combine(item.RepositoryRoot ?? root, orig)));
    }

    /// <summary>比べるためのパスの形（区切りを \ に揃えた絶対パス）。</summary>
    internal static string NormalizeSessionPath(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\', '/'); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
}
