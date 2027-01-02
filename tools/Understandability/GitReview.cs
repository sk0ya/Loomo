using System.Diagnostics;
using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

static class GitReview
{
    internal static string Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") {
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true, UseShellExecute = false
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException(error.GetAwaiter().GetResult());
        return output;
    }

    // Git をファイルごとに起動せず、各版の blob をまとめて読む。
    static Dictionary<string, string> Sources(string revision, IEnumerable<string> files)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var requested = files.ToArray();
        if (requested.Length == 0) return result;
        var info = new ProcessStartInfo("git", "cat-file --batch") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardInput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false)
        };
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var input = process.StandardInput;
        var output = process.StandardOutput.BaseStream;
        try {
            foreach (var file in requested) {
                if (file.Contains('\n') || file.Contains('\r')) throw new IOException("改行入りのファイル名には対応していません。");
                input.Write($"{revision}:{file}\n");
                input.Flush();
                var header = new StringBuilder();
                for (int b; (b = output.ReadByte()) != '\n';) {
                    if (b == -1 || header.Length > 1024) throw new IOException($"Git の応答が不正です {file}");
                    header.Append((char)b);
                }
                var parts = header.ToString().Split(' ');
                if (parts.Length != 3 || parts[1] != "blob" || !int.TryParse(parts[2], out int length))
                    throw new IOException($"取得できません {revision} {file}");
                var bytes = new byte[length];
                output.ReadExactly(bytes);
                if (output.ReadByte() != '\n') throw new IOException($"Git の応答が不正です {file}");
                using var reader = new StreamReader(new MemoryStream(bytes));
                result[file] = reader.ReadToEnd();
            }
        } finally {
            input.Close();
        }
        process.WaitForExit();
        if (process.ExitCode != 0) throw new IOException(error.GetAwaiter().GetResult());
        return result;
    }

    internal record Change(string Kind, MethodMetric? Before, MethodMetric? After, string[] Changes)
    {
        public int? PointsDelta => After?.Diagnosis.Points - Before?.Diagnosis.Points;
    }

    internal static object Summary(Change[] rows) => new {
        Total = rows.Length, Increased = rows.Count(r => r.PointsDelta > 0),
        Decreased = rows.Count(r => r.PointsDelta < 0),
        Added = rows.Count(r => r.Before == null), Removed = rows.Count(r => r.After == null),
        Moved = rows.Count(r => r.Kind == "移動・改名候補")
    };

    internal static IEnumerable<object> SelectChanges(Change[] rows, int? limit)
    {
        if (limit == null) return rows;
        return rows.OrderByDescending(r => r.PointsDelta > 0)
            .ThenByDescending(r => r.PointsDelta ?? r.After?.Diagnosis.Points ?? int.MinValue)
            .Take(limit.Value).Select(r => {
                var m = r.After ?? r.Before!;
                return new { r.Kind, m.File, m.Line, m.Key, r.PointsDelta,
                    Previous = r.Before?.Diagnosis.Points, Current = r.After?.Diagnosis.Points,
                    r.Changes, m.Diagnosis.Relations, m.Diagnosis.UnresolvedCalls };
            });
    }

    internal static IEnumerable<Change> Compare(List<MethodMetric> before, List<MethodMetric> after)
    {
        // 同じ宣言を先に確定し、残った一意な本体だけを移動候補とする。
        var paired = new HashSet<MethodMetric>();
        foreach (var byBody in new[] { false, true }) {
            string Key(MethodMetric m) => byBody ? m.Body : m.Key;
            var left = before.Where(m => !paired.Contains(m)).ToLookup(Key);
            var right = after.Where(m => !paired.Contains(m)).ToLookup(Key);
            foreach (var group in left) {
                if (group.Key == "" || group.Count() != 1 || right[group.Key].Count() != 1) continue;
                var a = group.Single();
                var b = right[group.Key].Single();
                paired.Add(a);
                paired.Add(b);
                var changes = new List<string>();
                void Delta(string name, int x, int y) {
                    if (x != y) changes.Add($"{name} {x}→{y}");
                }
                Delta("推定 pt", a.Diagnosis.Points, b.Diagnosis.Points);
                void Concepts(string label, IEnumerable<string> oldIds, IEnumerable<string> newIds) {
                    foreach (var id in newIds.Except(oldIds)) changes.Add($"{label}追加 {id}");
                    foreach (var id in oldIds.Except(newIds)) changes.Add($"{label}削除 {id}");
                }
                Concepts("知識", a.Diagnosis.Knowledge.Select(k => k.Id), b.Diagnosis.Knowledge.Select(k => k.Id));
                Concepts("関係", a.Diagnosis.Relations.Select(k => k.Id), b.Diagnosis.Relations.Select(k => k.Id));
                Delta("文", a.Statements, b.Statements);
                Delta("分岐", a.Branches, b.Branches);
                Delta("引数", a.Parameters, b.Parameters);
                Delta("無名の真偽値", a.Flags, b.Flags);
                void Fields(string action, string[] oldFields, string[] newFields) {
                    foreach (var f in newFields.Except(oldFields)) changes.Add($"{action}追加 {f}");
                    foreach (var f in oldFields.Except(newFields)) changes.Add($"{action}削除 {f}");
                }
                Fields("読取候補", a.FieldsRead, b.FieldsRead);
                Fields("書込候補", a.FieldsWritten, b.FieldsWritten);
                if (a.Static != b.Static) changes.Add(b.Static ? "static 化" : "インスタンス化");
                var moved = byBody || a.File != b.File;
                if (moved || changes.Count > 0 || a.Body != b.Body)
                    yield return new(moved ? "移動・改名候補" : "変更", a, b, changes.ToArray());
            }
        }
        foreach (var a in before.Where(m => !paired.Contains(m))) yield return new("削除", a, null, []);
        foreach (var b in after.Where(m => !paired.Contains(m))) yield return new("追加", null, b, []);
    }

    public static int Run(string[] args, KnowledgeEngine engine, bool json, int? limit)
    {
        var refs = args;
        if (refs.Length > 2 || refs.Any(a => a.StartsWith('-')))
            throw new ArgumentException("diff [基準コミット [比較先コミット]] [--json]");
        Directory.SetCurrentDirectory(Git("rev-parse", "--show-toplevel").TrimEnd('\r', '\n'));
        string Resolve(string revision) => Git("rev-parse", "--verify", "--end-of-options", revision + "^{commit}").Trim();
        var from = Resolve(refs.FirstOrDefault() ?? "HEAD");
        var to = refs.Length == 2 ? Resolve(refs[1]) : null;
        var command = new List<string> { "diff", "--no-renames", "--name-status", "-z", from };
        if (to != null) command.Add(to);
        command.AddRange(["--", "*.cs"]);
        var entries = Git(command.ToArray()).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var paths = new SortedDictionary<string,string>(StringComparer.Ordinal);
        for (int i = 0; i < entries.Length; i += 2) paths[entries[i+1]] = entries[i];
        if (to == null)
            foreach (var file in Git("ls-files", "--others", "--exclude-standard", "-z", "--", "*.cs")
                .Split('\0', StringSplitOptions.RemoveEmptyEntries))
                paths[file] = paths.ContainsKey(file) ? "M" : "A";
        var left = new List<SyntaxTree>();
        var right = new List<SyntaxTree>();
        void Parse(List<SyntaxTree> list, string file, string source, string side) {
            if (source.TrimStart().StartsWith("// <auto-generated")) return;
            var tree = CSharpSyntaxTree.ParseText(source, path: Path.GetFullPath(file));
            var error = tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
            if (error != null) throw new IOException($"{side} {error}");
            list.Add(tree);
        }
        var previous = Sources(from, paths.Where(p => p.Value != "A").Select(p => p.Key));
        var current = to == null ? null : Sources(to, paths.Where(p => p.Value != "D").Select(p => p.Key));
        foreach (var (file, status) in paths) {
            if (file.Split('/').Any(p => p is "bin" or "obj" or "node_modules") ||
                file.EndsWith(".g.cs") || file.EndsWith(".Designer.cs")) continue;
            if (status is not ("A" or "D" or "M")) throw new IOException($"比較できない状態 {status} {file}");
            if (status != "A") Parse(left, file, previous[file], "変更前");
            if (status != "D") Parse(right, file, current == null ? File.ReadAllText(file) : current[file], "変更後");
        }
        var root = Directory.GetCurrentDirectory();
        var rows = Compare(MethodMetrics.Collect(left, root, engine), MethodMetrics.Collect(right, root, engine)).ToArray();
        var files = left.Concat(right).Select(t => Path.GetRelativePath(root, t.FilePath)).Distinct().ToArray();
        var similarity = CloneSearch.Find(from,
            rows.Where(r => r.After != null && r.Before?.Body != r.After.Body).Select(r => r.After!),
            right, rows.Where(r => r.Before != null).Select(r => r.Before!));
        var increases = rows.Where(r => r.Before != null && r.After != null &&
            r.After.Diagnosis.Points > r.Before.Diagnosis.Points).ToArray();
        if (json) {
            Output.Write(new { Command = "diff", Catalog = limit == null ? engine.Catalog : null,
                Estimated = true, Increased = increases.Length, From = from, To = to ?? "WORKTREE",
                Files = files.Take(limit ?? files.Length), FileCount = files.Length, Summary = Summary(rows),
                Methods = SelectChanges(rows, limit), SimilarityCount = similarity.Count,
                Similarity = similarity.Take(limit ?? similarity.Count) });
            return 0;
        }
        Console.WriteLine($"{from[..8]} → {to?[..8] ?? "作業ツリー"}  変更対象 {files.Length} ファイル、メソッド差分 {rows.Length} 件");
        Console.WriteLine($"推定点が増えた既存メソッド {increases.Length} 件。点数は未検証の仮の重みです。");
        foreach (var row in increases.Concat(rows.Except(increases))) {
            var m = row.After ?? row.Before!;
            Console.WriteLine($"{row.Kind} {m.File}:{m.Line} {m.Key}");
            if (row.Kind == "移動・改名候補") Console.WriteLine($"  元 {row.Before!.File}:{row.Before.Line} {row.Before.Key}");
            if (row.After != null)
                foreach (var link in m.Diagnosis.Relations) {
                    var rule = engine.Catalog.Relations.Single(r => r.Id == link.Id);
                    Console.WriteLine($"  {string.Join("→", link.Lines)} 行  {link.Evidence}  {rule.Reason} {rule.Suggestion}");
                }
            Console.WriteLine("  " + (row.Changes.Length > 0 ? string.Join(" / ", row.Changes) :
                row.Before == null || row.After == null ? $"推定 {m.Diagnosis.Points} pt / 文 {m.Statements} / 分岐 {m.Branches} / 無名の真偽値 {m.Flags}" : "指標に変化なし"));
        }
        Console.WriteLine($"追加・変更処理に似た既存コード {similarity.Count} 件");
        foreach (var match in similarity) {
            Console.WriteLine($"類似 {match.Score:P0} {match.Added.File}:{match.Added.Line} → {match.Existing.File}:{match.Existing.Line}");
            Console.WriteLine($"  {match.Added.Name} ↔ {match.Existing.Name}  {string.Join(" / ", match.Evidence)}");
        }
        Console.WriteLine("類似度は正規化した 5 トークン集合の一致度です。比較元の行番号を表示します。");
        Console.WriteLine("変更ファイル内の通常メソッドのみ。外部・未解決の状態依存は集計外。");
        return 0;
    }
}
