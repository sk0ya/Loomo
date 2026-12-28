using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;


namespace sk0ya.Loomo.App.Services;

/// <summary>テンプレートから作った結果。<see cref="Created"/> の先頭がいちばん主なファイル（開く・選ぶ対象）。
/// <see cref="Note"/> は人に伝えること（.fsproj に足した、など）。</summary>
public sealed record NewFileCreation(IReadOnlyList<string> Created, string? Note);

/// <summary>テンプレートから実際に作る。作ったものはファイル操作の履歴に 1 手として積む（Ctrl+Z で取り消せる）。</summary>
public static class NewFileTemplateCreator
{
    /// <summary>作る。作れなかったら <see cref="InvalidOperationException"/>（人に見せる文）。</summary>
    public static async Task<NewFileCreation> CreateAsync(
        NewFileTemplate template,
        string typedName,
        NewFileLocation location,
        FolderTreeCommandHandler commands,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> created;
        if (template.IsDotnetNew)
        {
            var values = NewFileTemplatePlanner.ValuesFor(template, typedName, location);
            if (template.NeedsName && values.Name.Length == 0)
                throw new InvalidOperationException("名前を入力してください。");
            var entries = await DotnetNewTemplates.CreateAsync(template, values.Name, location, cancellationToken);
            if (entries.Count == 0)
                throw new InvalidOperationException("dotnet new は成功しましたが、新しいファイルは増えませんでした（同じ名前のファイルがあると何もしません）。");
            using (commands.History.BeginBatch())
                foreach (var (path, isDirectory) in entries)
                    commands.RecordCreated(path, isDirectory);
            created = entries.Select(entry => entry.Path).ToList();
        }
        else
        {
            var planned = NewFileTemplatePlanner.Plan(template, typedName, location, out var error);
            if (error is not null)
                throw new InvalidOperationException(error);
            if (planned.Count == 0)
                throw new InvalidOperationException("このテンプレートには作るファイルがありません。");
            var existing = NewFileTemplatePlanner.Existing(planned);
            if (existing.Count > 0)
                throw new InvalidOperationException($"{string.Join("、", existing.Select(Path.GetFileName))} はもうあります。");
            var written = new List<string>();
            using (commands.History.BeginBatch())
                foreach (var file in planned)
                    written.Add(file.Bytes is { } bytes
                        ? commands.CreateFile(file.FullPath, bytes)
                        : commands.CreateFile(file.FullPath, file.Content));
            created = written;
        }

        var note = AddToFSharpProject(template, location, created);
        return new NewFileCreation(created, note);
    }

    private static string? AddToFSharpProject(NewFileTemplate template, NewFileLocation location, IReadOnlyList<string> created)
    {
        if (location.Project is not { Language: "F#" } project)
            return null;
        if (!template.AddToFSharpCompile && !template.IsDotnetNew && template.Source != NewFileTemplateSource.VisualStudio)
            return null;
        try
        {
            var added = FSharpCompileOrder.Append(project.ProjectPath, created);
            return added.Count == 0
                ? null
                : $"{Path.GetFileName(project.ProjectPath)} のコンパイル順の最後に {string.Join("、", added)} を足しました（ファイルの作成を取り消しても、この行は残ります）。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return $"{Path.GetFileName(project.ProjectPath)} へ足せませんでした（{ex.Message}）。ビルドに入れるには Compile を手で足してください。";
        }
    }
}
