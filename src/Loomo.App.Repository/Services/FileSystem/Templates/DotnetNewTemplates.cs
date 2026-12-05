using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Processes;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.Services;

/// <summary>dotnet new の項目テンプレート。一覧は <c>dotnet new list --type item</c> の表を読み、作るのは dotnet に任せる。
/// dotnet new は上のフォルダーのプロジェクトを MSBuild で評価するので数秒〜数十秒かかる——一覧はディスクに覚えて
/// 次からすぐ出し、作成は待っている間も窓を固めない。</summary>
public static class DotnetNewTemplates
{
    private static readonly TimeSpan ListTimeout = TimeSpan.FromMinutes(3);
    private static readonly object RefreshLock = new();
    private static Task<DotnetNewList>? _refresh;

    /// <summary>ファイル名が決まっていて名前を聞かない種類（gitignore・global.json …）。</summary>
    private static readonly HashSet<string> FixedNameShortNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "viewimports", "viewstart", "webconfig",
    };

    private static string CachePath => Path.Combine(LoomoDataPaths.Local, "templates", "dotnet-new-items.txt");

    /// <summary>覚えている一覧（無ければ null）。すぐ返る。</summary>
    public static IReadOnlyList<NewFileTemplate>? Cached()
    {
        try
        {
            return File.Exists(CachePath) ? ParseList(File.ReadAllText(CachePath)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>dotnet に一覧を聞き直す（この process で 1 回だけ。2 回目からは同じ結果）。成功したら覚え直す。</summary>
    public static Task<DotnetNewList> RefreshAsync()
    {
        lock (RefreshLock)
            return _refresh ??= Task.Run(RefreshCoreAsync);
    }

    private static async Task<DotnetNewList> RefreshCoreAsync()
    {
        using var timeout = new CancellationTokenSource(ListTimeout);
        try
        {
            var (exit, stdout, stderr) = await RunDotnetAsync(
                ["new", "list", "--type", "item"], workingDirectory: null, timeout.Token);
            if (exit != 0)
                return new DotnetNewList([], FirstLine(stderr, stdout) ?? $"dotnet new list が終了コード {exit} で終わりました。");
            var templates = ParseList(stdout);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                File.WriteAllText(CachePath, stdout);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            return new DotnetNewList(templates, null);
        }
        catch (OperationCanceledException)
        {
            return new DotnetNewList([], "dotnet new の一覧が 3 分で返らなかったので打ち切りました。");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return new DotnetNewList([], $"dotnet を起動できませんでした: {ex.Message}");
        }
    }

    /// <summary><c>dotnet new list</c> の表を読む。列の幅は見た目の幅（全角は 2）で揃っているので、区切りの「----」の
    /// 位置を見た目の桁で取り、各行も見た目の桁で切る。</summary>
    public static IReadOnlyList<NewFileTemplate> ParseList(string output)
    {
        var lines = output.Replace("\r", "").Split('\n');
        var dashIndex = Array.FindIndex(lines, line => line.Trim().Length > 0 && line.Trim().All(c => c is '-' or ' '));
        if (dashIndex < 0)
            return [];
        var columns = new List<(int Start, int End)>();
        var dashes = lines[dashIndex];
        for (var i = 0; i < dashes.Length; i++)
        {
            if (dashes[i] != '-') continue;
            var start = i;
            while (i < dashes.Length && dashes[i] == '-') i++;
            columns.Add((start, i));
        }
        if (columns.Count < 2)
            return [];

        var templates = new List<NewFileTemplate>();
        foreach (var line in lines.Skip(dashIndex + 1))
        {
            if (line.Trim().Length == 0)
                break;
            var cells = SliceByDisplayColumns(line, columns);
            var title = cells[0];
            var shortName = cells[1].Split(',')[0].Trim();
            if (title.Length == 0 || shortName.Length == 0)
                continue;
            var languages = cells.Count > 2
                ? cells[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(language => language.Trim('[', ']')).Where(language => language.Length > 0).ToList()
                : [];
            var tags = cells.Count > 3 ? cells[3] : "";
            var fixedName = FixedNameShortNames.Contains(shortName)
                || tags.Split('/').Any(tag => tag is "Config" or "MSBuild");
            templates.Add(new NewFileTemplate
            {
                Id = "dotnet:" + shortName,
                Title = title,
                Group = "dotnet new",
                Source = NewFileTemplateSource.DotnetNew,
                Language = languages.FirstOrDefault(),
                Description = $"dotnet new {shortName}" + (tags.Length > 0 ? $"（{tags}）" : ""),
                NeedsName = !fixedName,
                DotnetShortName = shortName,
                DotnetLanguages = languages,
            });
        }
        return templates;
    }

    private static List<string> SliceByDisplayColumns(string line, IReadOnlyList<(int Start, int End)> columns)
    {
        var cells = new List<string>();
        var builders = columns.Select(_ => new StringBuilder()).ToList();
        var column = 0;
        foreach (var ch in line)
        {
            var index = columns.Count - 1;
            for (var c = 0; c < columns.Count - 1; c++)
                if (column < columns[c + 1].Start) { index = c; break; }
            builders[index].Append(ch);
            column += DisplayWidth(ch);
        }
        cells.AddRange(builders.Select(builder => builder.ToString().Trim()));
        return cells;
    }

    /// <summary>端末での見た目の幅（全角・CJK は 2）。</summary>
    internal static int DisplayWidth(char ch)
        => ch switch
        {
            >= 'ᄀ' and <= 'ᅟ' => 2,
            >= '⺀' and <= '꓏' => 2,
            >= '가' and <= '힣' => 2,
            >= '豈' and <= '﫿' => 2,
            >= '︰' and <= '﹏' => 2,
            >= '＀' and <= '｠' => 2,
            >= '￠' and <= '￦' => 2,
            _ => 1,
        };

    /// <summary>dotnet new で作る。作られたもの（新しく現れたファイル・フォルダー）を返す。失敗したら
    /// <see cref="InvalidOperationException"/>（dotnet の言葉の最初の行を添える）。</summary>
    public static async Task<IReadOnlyList<(string Path, bool IsDirectory)>> CreateAsync(
        NewFileTemplate template, string? name, NewFileLocation location, CancellationToken cancellationToken)
    {
        if (template.DotnetShortName is not { } shortName)
            throw new InvalidOperationException("dotnet new のテンプレートではありません。");
        var args = new List<string> { "new", shortName, "-o", location.Directory, "--no-update-check" };
        if (template.NeedsName && name is { Length: > 0 })
            args.AddRange(["-n", name]);
        // F# のプロジェクトでは、対応していれば F# 版を選ぶ（既定は先頭の言語＝たいてい C#）。
        if (location.Project?.Language is { } projectLanguage && template.DotnetLanguages.Count > 1
            && template.DotnetLanguages.Contains(projectLanguage, StringComparer.OrdinalIgnoreCase))
            args.AddRange(["--language", projectLanguage]);

        var before = Snapshot(location.Directory);
        var (exit, stdout, stderr) = await RunDotnetAsync(args, location.Directory, cancellationToken);
        if (exit != 0)
            throw new InvalidOperationException(
                "dotnet new が失敗しました: " + (FirstLine(stderr, stdout) ?? $"終了コード {exit}"));
        var after = Snapshot(location.Directory);
        var created = after.Keys.Where(path => !before.ContainsKey(path)).ToList();
        // 新しいフォルダーの中身は、そのフォルダーの作成に含める（取り消しはフォルダーごと捨てる）。
        var createdDirectories = created.Where(path => after[path]).ToList();
        return created
            .Where(path => !createdDirectories.Any(directory =>
                path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Select(path => (path, after[path]))
            .ToList();
    }

    private static Dictionary<string, bool> Snapshot(string directory)
    {
        var entries = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        void Walk(string current, int depth)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                    entries[file] = false;
                if (depth >= 4) return;
                foreach (var sub in Directory.EnumerateDirectories(current))
                {
                    var name = Path.GetFileName(sub);
                    if (name is "bin" or "obj" or "node_modules" or ".git" or ".vs") continue;
                    entries[sub] = true;
                    Walk(sub, depth + 1);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        Walk(directory, 0);
        return entries;
    }

    private static string? FirstLine(params string[] outputs)
        => outputs.SelectMany(output => output.Replace("\r", "").Split('\n'))
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.Length > 0);

    private static async Task<(int Exit, string Stdout, string Stderr)> RunDotnetAsync(
        IReadOnlyList<string> args, string? workingDirectory, CancellationToken cancellationToken)
    {
        using var process = new Process();
        process.StartInfo.FileName = "dotnet";
        foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
        if (workingDirectory is { Length: > 0 } && Directory.Exists(workingDirectory))
            process.StartInfo.WorkingDirectory = workingDirectory;
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.CreateNoWindow = true;
        // 入力を閉じておく（何かを聞かれても待ち続けない）。
        process.StartInfo.RedirectStandardInput = true;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        process.StartInfo.StandardOutputEncoding = Encoding.UTF8;
        process.StartInfo.StandardErrorEncoding = Encoding.UTF8;
        // 出力を読みながら dotnet を起こすと、常駐した MSBuild ノードがパイプを握って EOF が来ないことがある。
        process.StartInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        process.StartInfo.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        process.StartInfo.Environment["DOTNET_NOLOGO"] = "1";
        process.StartInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = System.Globalization.CultureInfo.CurrentUICulture.Name;

        process.Start();
        process.StandardInput.Close();
        // 出力はプールではなく専用スレッドで読む（ChildProcessIo・§31.16）。
        var stdoutTask = ChildProcessIo.ReadToEndAsync(process.StandardOutput, "dotnet-new:stdout");
        var stderrTask = ChildProcessIo.ReadToEndAsync(process.StandardError, "dotnet-new:stderr");
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        return (process.ExitCode, await stdoutTask, await stderrTask);
    }
}

/// <summary>dotnet new の一覧を聞いた結果。読めなかったときは <see cref="Error"/> に理由。</summary>
public sealed record DotnetNewList(IReadOnlyList<NewFileTemplate> Templates, string? Error);
