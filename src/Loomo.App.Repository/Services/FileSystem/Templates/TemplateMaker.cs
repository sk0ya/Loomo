using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>「この文字を、使うときに聞く欄にする」の 1 組。</summary>
public sealed record TemplateReplacement(string From, string Field);

/// <summary>テンプレートにする元のファイル。<see cref="Text"/> が null なら文字として読めない（そのまま写す）。</summary>
public sealed record TemplateSourceFile(string RelativePath, byte[] Bytes, DecodedText? Text);

/// <summary>いまあるファイルからテンプレートを作る（§3）。元のファイルは読むだけ。</summary>
public static class TemplateMaker
{
    public const int MaxFiles = 200;
    public const long MaxBytes = 20 * 1024 * 1024;

    /// <summary>選んだファイル・フォルダーを読む。フォルダーは名前ごと入れる（名前も欄にできる）。<c>.git</c> は入れない。
    /// 入れられないときは <see cref="InvalidOperationException"/>（人に見せる文）。</summary>
    public static IReadOnlyList<TemplateSourceFile> ReadSources(IReadOnlyList<string> paths)
    {
        var all = paths.Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // フォルダーとその中身を両方選んでいたら、フォルダーの方だけ。
        var roots = all.Where(path => !all.Any(other => IsUnder(path, other))).ToList();
        if (roots.Count == 0)
            throw new InvalidOperationException("ファイルが選ばれていません。");
        var basePath = CommonParent(roots);

        var files = new List<TemplateSourceFile>();
        long total = 0;
        try
        {
            foreach (var path in roots.SelectMany(Enumerate))
            {
                if (files.Count >= MaxFiles)
                    throw new InvalidOperationException($"ファイルが多すぎます（{MaxFiles} 個まで）。必要なものだけ選んでください。");
                total += new FileInfo(path).Length;
                if (total > MaxBytes)
                    throw new InvalidOperationException($"大きすぎます（合わせて {MaxBytes / 1024 / 1024} MB まで）。必要なものだけ選んでください。");
                var relative = Path.GetRelativePath(basePath, path);
                if (relative.Equals(FolderTemplates.ManifestName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"{FolderTemplates.ManifestName} はテンプレートの設定に使う名前なので入れられません。フォルダーごと選ぶか、名前を変えてください。");
                var bytes = File.ReadAllBytes(path);
                files.Add(new TemplateSourceFile(relative, bytes, TextFileEncoding.Decode(bytes)));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"読めませんでした: {ex.Message}", ex);
        }
        if (files.Count == 0)
            throw new InvalidOperationException("選んだフォルダーにファイルがありません。");
        return files;
    }

    private static bool IsUnder(string path, string folder)
    {
        var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string CommonParent(IReadOnlyList<string> roots)
    {
        var parent = Path.GetDirectoryName(roots[0])
            ?? throw new InvalidOperationException("ドライブそのものはテンプレートにできません。");
        while (!roots.All(path => IsUnder(path, parent)))
            parent = Path.GetDirectoryName(parent)
                ?? throw new InvalidOperationException("別のドライブのファイルは 1 つのテンプレートにまとめられません。");
        return parent;
    }

    private static IEnumerable<string> Enumerate(string path)
    {
        if (!Directory.Exists(path))
            return [path];
        // リンク先（ジャンクション）へは入らない：循環で終わらなくなる。
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        return Directory.EnumerateFiles(path, "*", options)
            .Concat(Directory.EnumerateDirectories(path, "*", options)
                .Where(folder => !Path.GetFileName(folder).Equals(".git", StringComparison.OrdinalIgnoreCase))
                .SelectMany(Enumerate));
    }

    /// <summary>文字を欄に変える。1 回なめるだけで、入れた欄の中をもう一度置き換えない。同じ場所に当たるなら長い方。</summary>
    public static string Apply(string text, IReadOnlyList<TemplateReplacement> replacements)
    {
        var ordered = replacements.Where(item => item.From.Length > 0).OrderByDescending(item => item.From.Length).ToList();
        var builder = new StringBuilder(text.Length);
        var position = 0;
        while (position < text.Length)
        {
            TemplateReplacement? hit = null;
            var at = text.Length;
            foreach (var item in ordered)
            {
                // 見つけた場所より手前だけを探す。同じ場所なら先に見た（長い）方が勝つ。
                var length = Math.Min(text.Length - position, at - position + item.From.Length);
                var index = text.IndexOf(item.From, position, length, StringComparison.Ordinal);
                if (index >= 0 && index < at)
                    (hit, at) = (item, index);
            }
            if (hit is null)
                break;
            builder.Append(text, position, at - position).Append("{{").Append(hit.Field).Append("}}");
            position = at + hit.From.Length;
        }
        return builder.Append(text, position, text.Length - position).ToString();
    }

    public static bool Occurs(TemplateSourceFile file, string from)
        => from.Length > 0 && (file.RelativePath.Contains(from, StringComparison.Ordinal)
           || file.Text?.Text.Contains(from, StringComparison.Ordinal) == true);

    /// <summary>「毎回変わる文字 → 欄の名前」の 1 行の直すところ。無ければ空。</summary>
    /// <param name="above">上の行の「毎回変わる文字」。</param>
    public static string RowProblem(string from, string field, IEnumerable<string> above, IReadOnlyList<TemplateSourceFile> sources)
        => from.Length > 0 && above.Contains(from) ? $"「{from}」はもう上にあります。"
            : from.Length > 0 && !sources.Any(source => Occurs(source, from)) ? $"「{from}」はどのファイルにもありません。"
            : field.Length > 0 && !FolderTemplates.IsValidFieldName(field) ? "名前に { } とファイル名に使えない文字は使えません。"
            : "";

    /// <summary>保存されるファイルの中身の見え方。</summary>
    public static string Preview(TemplateSourceFile file, IReadOnlyList<TemplateReplacement> replacements)
    {
        const int Limit = 20_000;
        if (file.Text is not { } text) return "（文字のファイルではないので、そのまま写します）";
        var content = Apply(text.Text, replacements);
        return content.Length == 0 ? "（空のファイル）"
            : content.Length > Limit ? content[..Limit] + Environment.NewLine + "…" : content;
    }

    /// <summary>名前がそのままフォルダー名になるので、使えない名前はここで断る。使えるなら null。</summary>
    public static string? TitleError(string title, string? root = null)
    {
        if (title.Length == 0)
            return "テンプレートの名前を入力してください。";
        if (title.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || title.StartsWith('.') || title.EndsWith('.'))
            return "名前に使えない文字が含まれています。";
        var folder = Path.Combine(root ?? LoomoFileTemplates.UserTemplatesDirectory, title);
        return Directory.Exists(folder) || File.Exists(folder)
            ? $"「{title}」はもうあります。別の名前にしてください。"
            : null;
    }

    /// <summary>保存して、できたフォルダーを返す。途中で失敗したら何も残さない。</summary>
    public static string Save(string title, IReadOnlyList<TemplateSourceFile> files,
        IReadOnlyList<TemplateReplacement> replacements, string? root = null)
    {
        title = title.Trim();
        if (TitleError(title, root) is { } problem)
            throw new InvalidOperationException(problem);
        var used = replacements.Where(item => files.Any(file => Occurs(file, item.From))).ToList();
        string? working = null;
        try
        {
            root ??= LoomoFileTemplates.EnsureUserTemplatesDirectory();
            working = Path.Combine(root, ".saving-" + Guid.NewGuid().ToString("N"));
            var target = Path.Combine(root, title);
            Directory.CreateDirectory(working);
            foreach (var file in files)
            {
                var path = Path.Combine(working, Apply(file.RelativePath, used));
                if (File.Exists(path))
                    throw new InvalidOperationException($"{Path.GetFileName(path)} が 2 つできてしまいます。欄の分け方を変えてください。");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var text = file.Text is null ? null : Apply(file.Text.Text, used);
                if (file.Text is null || text is null || text == file.Text.Text)
                    File.WriteAllBytes(path, file.Bytes);
                else if (!TextFileEncoding.TryWriteFile(path, file.Text, text))
                    throw new InvalidOperationException($"{file.RelativePath} の文字コード（{file.Text.Name}）では、その欄の名前を書けません。");
            }
            // 欄は必ず書く：元のファイルに {{…}} が文字として入っていても、欄と取り違えない。
            File.WriteAllText(Path.Combine(working, FolderTemplates.ManifestName), JsonSerializer.Serialize(
                new { title, fields = used.Select(item => item.Field).Distinct().ToArray() },
                new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            Directory.Move(working, target);
            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"保存できませんでした: {ex.Message}", ex);
        }
        finally
        {
            try
            {
                if (working is not null && Directory.Exists(working))
                    Directory.Delete(working, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
