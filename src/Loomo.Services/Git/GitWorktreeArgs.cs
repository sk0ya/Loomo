using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace sk0ya.Loomo.Services;

/// <summary>
/// 作業ツリー（<c>git worktree</c>）まわりの純粋なロジック：引数の組み立てと既定の置き場所。
/// git を起動しないので単体テストできる。
///
/// <para><b>既定の置き場所はリポジトリの外</b>（<c>&lt;親&gt;\&lt;リポジトリ名&gt;.worktrees\&lt;ブランチ&gt;</c>）。
/// リポジトリの中（<c>.worktrees/</c> 等）に置くと、Loomo のワークスペースは祖先／子孫関係のフォルダーを
/// 同時に持てない（<c>WorkspaceService.AddFolder</c> が拒む）ので「フォルダーとして追加」ができず、
/// エクスプローラーのツリー・検索・ビルドにも別ブランチの複製が丸ごと紛れ込む。</para>
/// </summary>
public static class GitWorktreeArgs
{
    public static string[] ListArgs() => new[] { "worktree", "list", "--porcelain" };

    /// <summary>作成の引数。パスは <c>--</c> の後ろに置けない（git worktree add は pathspec を取らない）ので、
    /// ブランチ名・起点が <c>-</c> で始まる入力はここで弾く（オプションとして解釈させない）。</summary>
    public static string[] AddArgs(GitWorktreeAddRequest request)
    {
        var args = new List<string> { "worktree", "add" };
        switch (request.Mode)
        {
            case GitWorktreeAddMode.NewBranch:
                args.Add("-b");
                args.Add(Checked(request.Branch, "ブランチ名"));
                args.Add(request.Path);
                if (!string.IsNullOrWhiteSpace(request.StartPoint))
                    args.Add(Checked(request.StartPoint, "起点"));
                break;
            case GitWorktreeAddMode.ExistingBranch:
                args.Add(request.Path);
                args.Add(Checked(request.Branch, "ブランチ名"));
                break;
            case GitWorktreeAddMode.Detached:
                args.Add("--detach");
                args.Add(request.Path);
                args.Add(Checked(string.IsNullOrWhiteSpace(request.StartPoint) ? "HEAD" : request.StartPoint, "起点"));
                break;
        }
        return args.ToArray();
    }

    /// <summary>削除の引数。<paramref name="force"/> は未コミットの変更・未追跡ファイルがあっても消す
    /// （ロック中は git が二重の <c>-f</c> を要求するが、ここでは出さない——ロックは先に解除させる）。</summary>
    public static string[] RemoveArgs(string path, bool force)
        => force
            ? new[] { "worktree", "remove", "--force", path }
            : new[] { "worktree", "remove", path };

    /// <summary><paramref name="path"/> の中に置かれた別のワークツリー（§24.134）。git は、中のワークツリーが無視されたフォルダーに
    /// あると変更なしと見なし、<c>--force</c> なしでも未コミットのファイルごと消す。</summary>
    public static IReadOnlyList<GitWorktreeInfo> NestedIn(IEnumerable<GitWorktreeInfo> worktrees, string path)
        => worktrees.Where(w => !w.IsBare && !w.IsSamePath(path) && w.Exists
            && Core.Files.WorkspacePaths.IsWithin(path, w.Path)).ToList();

    /// <summary>中に別のワークツリーがあるので消さない、という説明。無ければ null。</summary>
    public static string? NestedProblem(IReadOnlyList<GitWorktreeInfo> nested)
        => nested.Count == 0 ? null
            : "この中に別のワークツリーがあるので削除しません。先にそちらを片付けてください：\n"
              + string.Join("\n", nested.Select(w => $"{w.DisplayName}（{w.Path}）"));

    /// <summary>削除の失敗が「変更・未追跡があるので <c>--force</c> が要る」によるものか
    /// （<c>fatal: '…' contains modified or untracked files, use --force to delete it</c>）。</summary>
    public static bool RemoveNeedsForce(string? message)
        => message is not null
           && (message.Contains("modified or untracked", StringComparison.OrdinalIgnoreCase)
               || message.Contains("use --force", StringComparison.OrdinalIgnoreCase));

    public static string[] PruneArgs() => new[] { "worktree", "prune", "--verbose" };

    public static string[] LockArgs(string path, string? reason)
        => string.IsNullOrWhiteSpace(reason)
            ? new[] { "worktree", "lock", path }
            : new[] { "worktree", "lock", "--reason", reason.Trim(), path };

    public static string[] UnlockArgs(string path) => new[] { "worktree", "unlock", path };

    /// <summary>フォルダーを動かして見失ったワークツリーを、動かした先で繋ぎ直す（§24.75）。git は動かした先の <c>.git</c> ファイルから
    /// 本体の管理領域を引き、双方向の参照を書き直す。</summary>
    public static string[] RepairArgs(string movedPath) => new[] { "worktree", "repair", movedPath };

    /// <summary>
    /// 繋ぎ直す先として選んだフォルダーが、ワークツリーを動かしたものらしいか（§24.75）。らしくなければ理由を返す。
    /// リンクされたワークツリーの根には <c>.git</c> という<b>ファイル</b>（<c>gitdir: …</c>）がある——フォルダーならそれは本体のリポジトリ。
    /// </summary>
    public static string? RepairTargetProblem(string? movedPath)
    {
        if (string.IsNullOrWhiteSpace(movedPath) || !Directory.Exists(movedPath))
            return "フォルダーがありません。";
        var dotGit = Path.Combine(movedPath, ".git");
        if (Directory.Exists(dotGit))
            return "これはワークツリーではなく、リポジトリの本体です（.git がフォルダー）。";
        if (!File.Exists(dotGit))
            return "このフォルダーには .git がありません。動かしたワークツリーのフォルダーそのものを選んでください。";
        string first;
        try { first = File.ReadLines(dotGit).FirstOrDefault() ?? ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $".git を読めません: {ex.Message}"; }
        return first.StartsWith("gitdir:", StringComparison.Ordinal) ? null : ".git の中身がワークツリーのもの（gitdir: …）ではありません。";
    }

    /// <summary>未コミットの変更（未追跡を含む）を数えるための引数（作業ツリーの中で実行する）。</summary>
    public static string[] StatusArgs() => new[] { "--no-optional-locks", "status", "--porcelain" };

    /// <summary>
    /// 作業ツリーの既定の置き場所。<paramref name="mainWorktree"/>（メインの作業ツリー）の隣に
    /// <c>&lt;名前&gt;.worktrees</c> を作り、その下にブランチ名から作ったフォルダーを置く。
    /// </summary>
    public static string SuggestPath(string mainWorktree, string? branchOrName)
    {
        var trimmed = mainWorktree.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parent = Path.GetDirectoryName(trimmed) ?? trimmed;
        var repoName = Path.GetFileName(trimmed);
        var leaf = SanitizeFolderName(branchOrName);
        return Path.Combine(parent, $"{repoName}.worktrees", leaf.Length > 0 ? leaf : "worktree");
    }

    /// <summary>ブランチ名をフォルダー名にする。<c>feature/login</c> → <c>feature-login</c>。
    /// Windows で使えない文字は <c>-</c> に、末尾の <c>.</c>・空白は落とす（Explorer が扱えなくなる）。</summary>
    public static string SanitizeFolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var c in name.Trim())
            builder.Append(c is '/' or '\\' || invalid.Contains(c) ? '-' : c);
        var text = builder.ToString();
        while (text.Contains("--", StringComparison.Ordinal))
            text = text.Replace("--", "-", StringComparison.Ordinal);
        return text.Trim('-', '.', ' ');
    }

    /// <summary>ブランチ名・起点として渡してよい文字列か（空・先頭が <c>-</c>・空白入りは不可）。</summary>
    public static bool IsValidReference(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && !value.StartsWith('-')
           && !value.Any(char.IsWhiteSpace);

    /// <summary>ブランチ元を覚えておく設定キー（<c>branch.&lt;名前&gt;.loomo-base</c>）。名前に <c>.</c> や
    /// <c>/</c> が入っていても、git は最初と最後の <c>.</c> の間をそのまま副節として扱う。</summary>
    public static string OriginConfigKey(string branch) => $"branch.{branch}.loomo-base";

    /// <summary>ブランチの reflog（<c>git log -g --format=%gs</c>、新しい順）から作成元を拾う。
    /// 最後の行が <c>branch: Created from main</c> ならその <c>main</c>。<c>HEAD</c> から作られたものは
    /// 「どの枝だったか」が分からないので null（既定ブランチへ任せる）。</summary>
    public static string? ParseCreatedFrom(string? reflog)
    {
        const string marker = "branch: Created from ";
        var oldest = reflog?.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        if (oldest is null || !oldest.StartsWith(marker, StringComparison.Ordinal)) return null;
        var origin = oldest[marker.Length..].Trim();
        if (origin.StartsWith("refs/heads/", StringComparison.Ordinal)) origin = origin["refs/heads/".Length..];
        else if (origin.StartsWith("refs/remotes/", StringComparison.Ordinal)) origin = origin["refs/remotes/".Length..];
        return IsValidReference(origin) && !string.Equals(origin, "HEAD", StringComparison.Ordinal) ? origin : null;
    }

    private static string Checked(string? value, string what)
        => IsValidReference(value)
            ? value!.Trim()
            : throw new ArgumentException($"{what}「{value}」は使えません。", nameof(value));
}
