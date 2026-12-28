using System;
using System.Collections.Generic;
using System.IO;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>テンプレートの出どころ。一覧の並びと、作り方（文字列を置き換えて書く／dotnet new に任せる）を決める。</summary>
public enum NewFileTemplateSource
{
    /// <summary>Loomo 同梱のひな形。</summary>
    Builtin,
    /// <summary>%APPDATA%\Loomo\templates\ に置いた自分のテンプレート。</summary>
    User,
    /// <summary>dotnet new の項目テンプレート（作るのは dotnet）。</summary>
    DotnetNew,
    /// <summary>Visual Studio の項目テンプレート（.vstemplate）。</summary>
    VisualStudio,
    /// <summary>Rider の設定に自分で定義したファイルテンプレート。</summary>
    Rider,
}

/// <summary>テンプレートへ渡す値。<see cref="Name"/> は人が打った名前（拡張子を除く）。</summary>
public sealed record NewFileTemplateValues(
    string Name,
    string Namespace,
    string? ProjectName,
    string? RootNamespace)
{
    /// <summary>欄に打った値（フォルダーのテンプレートだけ。<see cref="NewFileTemplate.Fields"/>）。</summary>
    public IReadOnlyDictionary<string, string>? Fields { get; init; }
}

/// <summary>テンプレートが作る 1 ファイル。<see cref="TargetName"/> はテンプレートの書式のままのファイル名
/// （置き換えは <see cref="NewFileTemplate.Render"/> が行う）。</summary>
public sealed record NewFileTemplateFile(string TargetName, Func<string> ReadContent, bool ReplaceParameters = true)
{
    private Lazy<(byte[] Bytes, DecodedText? Text)>? _disk;

    /// <summary>ディスクのファイルをそのまま元にする場合の中身（1 回だけ読む）。作るときに文字コードと BOM を保ち、
    /// 文字として読めないもの（xlsx・画像）はバイトのまま写すために要る。</summary>
    public (byte[] Bytes, DecodedText? Text)? Disk => _disk?.Value;

    public static NewFileTemplateFile FromDisk(string targetName, string path)
    {
        var disk = new Lazy<(byte[] Bytes, DecodedText? Text)>(() =>
        {
            var bytes = File.ReadAllBytes(path);
            return (bytes, TextFileEncoding.Decode(bytes));
        });
        return new NewFileTemplateFile(targetName, () => disk.Value.Text?.Text ?? "") { _disk = disk };
    }
}

/// <summary>新規作成の一覧の 1 行。文字列を置き換えて書く種類（<see cref="Files"/>）と、
/// dotnet new に任せる種類（<see cref="DotnetShortName"/>）がある。</summary>
public sealed class NewFileTemplate
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    /// <summary>一覧の見出し（「C#」「自分のテンプレート」「Visual Studio — C#」…）。</summary>
    public required string Group { get; init; }
    public required NewFileTemplateSource Source { get; init; }
    /// <summary>"C#"／"F#"／"VB"／null。プロジェクトの言語と合うものを一覧の上に出す。</summary>
    public string? Language { get; init; }
    public string? Description { get; init; }
    /// <summary>名前を聞くか（gitignore・global.json のようにファイル名が決まっているものは聞かない）。</summary>
    public bool NeedsName { get; init; } = true;
    /// <summary>名前に拡張子が付いていたら、そのまま空のファイルとして作る（空のファイル・Markdown）。</summary>
    public bool AcceptsOwnExtension { get; init; }
    /// <summary>文字列を置き換えて書くファイル（dotnet new のときは空）。</summary>
    public IReadOnlyList<NewFileTemplateFile> Files { get; init; } = [];
    /// <summary>置き換えの書式（本文またはファイル名・値・そのファイルの出力名）。</summary>
    public Func<string, NewFileTemplateValues, string, string> Render { get; init; } = (text, _, _) => text;
    /// <summary>dotnet new の短い名前（dotnet new に任せる種類だけ）。</summary>
    public string? DotnetShortName { get; init; }
    /// <summary>dotnet new が対応している言語（"C#","F#","VB"）。</summary>
    public IReadOnlyList<string> DotnetLanguages { get; init; } = [];
    /// <summary>F# プロジェクトのコンパイル順（.fsproj の Compile）へ足すか。</summary>
    public bool AddToFSharpCompile { get; init; }

    /// <summary>作るときに聞く欄（フォルダーのテンプレートの「年月」など）。</summary>
    public IReadOnlyList<string> Fields { get; init; } = [];
    /// <summary>読めなかった理由（template.json の書き間違いなど）。一覧には出し、作るのは止める。</summary>
    public string? LoadError { get; init; }
    /// <summary>自分のテンプレートの実体（ファイルかフォルダー）。編集・削除の対象。</summary>
    public string? UserPath { get; init; }

    /// <summary>欄に値を入れたもの。あとは値の要らないテンプレートと同じに扱える。</summary>
    public NewFileTemplate Fill(IReadOnlyDictionary<string, string> fields) => new()
    {
        Id = Id, Title = Title, Group = Group, Source = Source, Language = Language, Description = Description,
        NeedsName = NeedsName, AcceptsOwnExtension = AcceptsOwnExtension, Files = Files, DotnetShortName = DotnetShortName,
        DotnetLanguages = DotnetLanguages, AddToFSharpCompile = AddToFSharpCompile, Fields = Fields, LoadError = LoadError,
        UserPath = UserPath,
        Render = (text, values, itemName) => Render(text, values with { Fields = fields }, itemName),
    };

    public bool IsDotnetNew => DotnetShortName is not null;

    public override string ToString() => Title;
}
