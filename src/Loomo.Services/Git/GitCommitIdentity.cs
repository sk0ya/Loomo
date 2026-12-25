using System;
namespace sk0ya.Loomo.Services;

/// <summary>
/// このリポジトリでコミットしたときに使われる名前とメール（<c>git config user.name / user.email</c> が解決する値）と、
/// それぞれがどこの設定から来たか。仕事用と個人用のリポジトリを並べたとき、違うメールでコミットするのをコミットの前に気づくため
/// （GitHub Desktop 4.0 のリポジトリごとの名前とメール）。書き換える口は持たない。
/// </summary>
public sealed record GitCommitIdentity(string? Name, string? Email, string? NameOrigin, string? EmailOrigin)
{
    public bool IsComplete => !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Email);

    /// <summary>名前もメールも、いつもの設定（システムか、グローバルの本体の設定ファイル）から来ている。
    /// リポジトリ・ワークツリーの設定や includeIf で読み込んだ別ファイルが勝っていれば false
    /// （＝ほかのリポジトリと違う名前でコミットするかもしれないので、コミット欄に出して気づかせる）。</summary>
    public bool UsesDefault { get; init; }

    /// <summary>
    /// <c>git config --show-scope --show-origin --get-regexp ^user\.(name|email)$</c> の出力を読む。
    /// 1 行は「scope TAB origin TAB key SP value」。同じ鍵が何度も出たら後の行が勝つ（git の解決と同じ）。
    /// </summary>
    public static GitCommitIdentity Parse(string output)
    {
        string? name = null, email = null, nameOrigin = null, emailOrigin = null;
        // git はグローバルの本体（~/.gitconfig）を先に、includeIf で読んだファイルをその後に出す。最初のグローバルの行のファイルが本体。
        string? globalFile = null;
        bool nameDefault = false, emailDefault = false;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var parts = line.Split('\t', 3);
            if (parts.Length < 3)
                continue;
            var space = parts[2].IndexOf(' ');
            var key = space < 0 ? parts[2] : parts[2][..space];
            var value = space < 0 ? "" : parts[2][(space + 1)..];
            var origin = DescribeOrigin(parts[0], parts[1]);
            if (parts[0] == "global")
                globalFile ??= parts[1];
            var isDefault = parts[0] == "system" || (parts[0] == "global" && parts[1] == globalFile);
            if (key.Equals("user.name", StringComparison.OrdinalIgnoreCase))
                (name, nameOrigin, nameDefault) = (value, origin, isDefault);
            else if (key.Equals("user.email", StringComparison.OrdinalIgnoreCase))
                (email, emailOrigin, emailDefault) = (value, origin, isDefault);
        }
        return new GitCommitIdentity(name, email, nameOrigin, emailOrigin) { UsesDefault = nameDefault && emailDefault };
    }

    /// <summary>「このリポジトリ（…/.git/config）」「グローバル（C:/Users/…/.gitconfig）」のように、人の言葉の出どころにする。</summary>
    internal static string DescribeOrigin(string scope, string origin)
    {
        var file = origin.StartsWith("file:", StringComparison.Ordinal) ? origin[5..] : origin;
        var label = scope switch
        {
            "local" => "このリポジトリ",
            "worktree" => "このワークツリー",
            "global" => "グローバル",
            "system" => "システム",
            "command" => "コマンドライン",
            _ => scope,
        };
        return string.IsNullOrEmpty(file) ? label : $"{label}（{file}）";
    }
}
