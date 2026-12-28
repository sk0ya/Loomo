using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Models;

namespace sk0ya.Loomo.Services;

/// <summary>ファイルシステムと FolderTree 選択状態を管理する IWorkspaceService 実装。</summary>
public sealed class WorkspaceService : IWorkspaceService
{
    private string? _selectedPath;
    // 変えるたびに作り直す（中身は書き換えない）。リポジトリの探索など裏のスレッドが列挙している最中にフォルダーが
    // 足されても、列挙が例外で落ちないように。
    private volatile string[] _folders = [];

    public IReadOnlyList<string> Folders => _folders;

    public string? PrimaryFolder => _folders is [var primary, ..] ? primary : null;

    public string? SelectedPath
    {
        get => _selectedPath;
        set
        {
            if (_selectedPath == value) return;
            _selectedPath = value;
            SelectionChanged?.Invoke(this, value);
        }
    }

    public event EventHandler<string?>? SelectionChanged;
    public event EventHandler<string?>? RootChanged;
    public event EventHandler? FoldersChanged;

    public void OpenFolder(string rootPath)
    {
        _folders = [Path.GetFullPath(rootPath)];
        RootChanged?.Invoke(this, PrimaryFolder);
        FoldersChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddFolder(string path)
    {
        var full = Path.GetFullPath(path);
        // 祖先/子孫関係の重複は足さない（この不変条件があるので、フォルダーごとに
        // 言語サーバーを立てても担当範囲が重ならない。§32.4.3）。
        if (_folders.Any(f => WorkspacePaths.IsWithin(f, full) || WorkspacePaths.IsWithin(full, f)))
            return;

        _folders = [.. _folders, full];
        FoldersChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveFolder(string path)
    {
        var full = Path.GetFullPath(path);
        var index = Array.FindIndex(_folders, f => f.Equals(full, StringComparison.OrdinalIgnoreCase));
        if (index <= 0) // 0件（未該当）または 0番目（プライマリ）は取り除かない
            return;

        _folders = _folders.Where((_, i) => i != index).ToArray();
        FoldersChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task<IReadOnlyList<FileNode>> ListAsync(string path, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var target = ResolvePath(path);
        if (!Directory.Exists(target))
            return Task.FromResult<IReadOnlyList<FileNode>>(Array.Empty<FileNode>());

        var dirs = Directory.EnumerateDirectories(target)
            .TakeWhile(_ => !ct.IsCancellationRequested)
            .Select(d => new FileNode(Path.GetFileName(d), d, true));
        var files = Directory.EnumerateFiles(target)
            .TakeWhile(_ => !ct.IsCancellationRequested)
            .Select(f => new FileNode(Path.GetFileName(f), f, false));
        var nodes = dirs.Concat(files).ToList();
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<FileNode>>(nodes);
    }

    public async Task<string> ReadFileAsync(string path, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var target = ResolvePath(path);
        if (!File.Exists(target)) return $"(ファイルが存在しません: {target})";
        return await File.ReadAllTextAsync(target, ct);
    }

    public string ResolvePath(string path)
    {
        var root = PrimaryFolder ?? Environment.CurrentDirectory;
        var full = string.IsNullOrWhiteSpace(path)
            ? Path.GetFullPath(root)
            : Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(root, path));

        // ワークスペースフォルダー配下に限定する（パストラバーサル防止）。
        // マルチルート：プライマリ以外に AddFolder で追加したフォルダー配下も許可対象に含める。
        if (_folders.Length > 0 && !WorkspacePaths.Contains(_folders, full))
            throw new UnauthorizedAccessException(
                $"ワークスペースフォルダー外へのアクセスは許可されていません: {full}");

        return full;
    }
}
