using System;
using System.Collections.Generic;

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
    string? RootNamespace);

/// <summary>テンプレートが作る 1 ファイル。<see cref="TargetName"/> はテンプレートの書式のままのファイル名
/// （置き換えは <see cref="NewFileTemplate.Render"/> が行う）。</summary>
public sealed record NewFileTemplateFile(string TargetName, Func<string> ReadContent, bool ReplaceParameters = true);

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

    public bool IsDotnetNew => DotnetShortName is not null;

    public override string ToString() => Title;
}
