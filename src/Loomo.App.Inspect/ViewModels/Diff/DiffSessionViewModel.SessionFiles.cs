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
/// 「この会話のファイル」（<see cref="DiffOpenTarget.CommitScope.SessionFiles"/>）があるときだけ一覧の上にチェックを 1 つ出し、
/// まずこの会話のファイルだけを並べる。外すと今までどおり全体。
/// <para>2026-12-09 まではトグル 2 つ（「この会話のファイル 0」「すべて 5」）の選び口だったが、何を選んでいるのか・どちらが
/// いまの状態なのかが分からず、0 件のまま空の本文を眺めることになった。「絞るかどうか」の 1 つのチェックにした。</para>
/// </summary>
public sealed partial class DiffSessionViewModel
{
    /// <summary>一覧をこの会話のファイルだけにするか（切り替えがあるときだけ効く）。</summary>
    [ObservableProperty] private bool _onlySessionFiles = true;

    /// <summary>切り替えを出すか：札から Claude の変更を開いて、範囲を見ているあいだ。</summary>
    public bool HasSessionFileFilter => Source == DiffSource.Git && _scope?.SessionFiles is not null;

    private int _sessionFileCount;
    private int _scopeFileCount;

    /// <summary>チェックの文字：何に絞るかと、この会話のファイルの数。「1 / 3」と全体を添えると、すぐ上の「ファイル 2/3」
    /// （何番目か）と同じ形で意味が違い、読み違えた。全体の数は外せば一覧と見出しが言う。</summary>
    public string SessionFilterLabel => $"この会話のファイルだけ（{_sessionFileCount}）";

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
        if (!_settingOnlySessionFilesQuietly && HasSessionFileFilter)
            _ = RefreshAsync(force: true);
    }

    private void NotifySessionFileFilter()
    {
        OnPropertyChanged(nameof(HasSessionFileFilter));
        OnPropertyChanged(nameof(SessionFilterLabel));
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
                ? $"この会話のファイルに変更はありません（ほかの変更 {others}）。チェック「この会話のファイルだけ」を外すと見られます。"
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
