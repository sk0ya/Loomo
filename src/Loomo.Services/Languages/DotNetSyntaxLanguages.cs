using Editor.Core.Extensibility;
using Editor.Core.Syntax;

namespace sk0ya.Loomo.Services.Languages;

/// <summary>.NET の言語（C#・F#・.sln）の字句器をエディタへ登録する唯一の入口。
/// エディタ本体以外の表示（Diff・TODO 検索など）にも同じ字句器を渡す。
/// <para>C# の IDE（Roslyn）は 2026-12-12 に撤去した。ここに残すのは色付けだけ（Roslyn を使わない軽い字句器）。</para></summary>
public static class DotNetSyntaxLanguages
{
    public static void Configure(SyntaxLanguageRegistry languages)
    {
        languages.Register(new SyntaxLanguageDescriptor("C#", [".cs"]),
            static () => new CSharpSyntaxLanguage(), RegistrationPolicy.Replace);
        languages.Register(new SyntaxLanguageDescriptor("Solution", [".sln", ".slnx"]),
            static () => new SolutionSyntax(), RegistrationPolicy.Replace);
        // エディタ本体のパッケージに F# が無いので、同じ .NET の言語としてここで足す。
        languages.Register(new SyntaxLanguageDescriptor("F#", [".fs", ".fsi", ".fsx"]),
            static () => new FSharpSyntaxLanguage(), RegistrationPolicy.Replace);
    }
}
