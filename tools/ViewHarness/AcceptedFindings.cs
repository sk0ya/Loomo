using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace ViewHarness;

/// <summary>シーンごとの「承知済みの指摘」（<c>accepted/&lt;scene&gt;.txt</c>）。載っている指摘は件数だけ出し、載っていない物を新しい指摘として扱う。
/// 書式: <c># 理由</c> の行の下に、その理由で承知した指摘を 1 行ずつ（<c>文字サイズ | 種類 | 場所 | 文言</c>）。
/// 行は出力の new-findings.txt から写す。日付・ハッシュなど実行や PC で変わる所だけ <c>*</c> にできる。
/// 理由が「未修正」で始まるものは、わざとではなく直していない欠けとして件数を分けて出す。理由の無い行は失敗させる。</summary>
public sealed partial class AcceptedFindings
{
    private readonly List<(Regex Pattern, bool Unfixed)> _entries = [];

    public static string PathFor(string scene, [CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "accepted", scene + ".txt");

    public static AcceptedFindings Load(string path)
    {
        var accepted = new AcceptedFindings();
        if (!File.Exists(path)) return accepted;
        var reason = "";
        var no = 0;
        foreach (var raw in File.ReadLines(path))
        {
            no++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#')) { reason = line[1..].Trim(); continue; }
            if (reason.Length == 0) throw new InvalidDataException($"{path}:{no} 理由（# の行）が無い: {line}");
            accepted._entries.Add((new Regex("^" + Regex.Escape(line).Replace(@"\*", ".*") + "$"), reason.StartsWith("未修正", StringComparison.Ordinal)));
        }
        return accepted;
    }

    public bool Contains(string key, out bool unfixed)
    {
        foreach (var entry in _entries)
        {
            if (!entry.Pattern.IsMatch(key)) continue;
            unfixed = entry.Unfixed;
            return true;
        }
        unfixed = false;
        return false;
    }

    /// <summary>照合の鍵。寸法は環境で揺れるので落とす。コントラストの値は残す（配色が悪くなったら新しい指摘になる）。</summary>
    public static string Key(double px, Inspector.Finding f) =>
        $"{px:0.#} | {f.Kind} | {f.Where} | {Measures().Replace(f.Message, "")}";

    [GeneratedRegex(@"（(要|見えるのは) [^）]*）")]
    private static partial Regex Measures();
}
