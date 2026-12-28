using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>新規ファイルのテンプレート：名前空間の決め方・同梱のひな形・Visual Studio／Rider／dotnet new の読み取り・
/// 作成と取り消し・右クリック「新規作成 ▸」の候補。</summary>
public sealed class NewFileTemplateTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"loomo-newfile-{Guid.NewGuid():N}")).FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* 一時フォルダの削除失敗は無視 */ }
    }

    private string Project(string folder, string fileName, string xml)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, folder)).FullName;
        var path = Path.Combine(directory, fileName);
        File.WriteAllText(path, xml);
        return directory;
    }

    [Fact]
    public void 名前空間はRootNamespaceとフォルダーから決まる()
    {
        var projectDir = Project("App", "My-App.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><RootNamespace>Company.App</RootNamespace></PropertyGroup></Project>");
        var models = Directory.CreateDirectory(Path.Combine(projectDir, "Models", "2nd-level")).FullName;

        var location = NewFileLocation.For(models, _root);

        Assert.Equal("C#", location.Project!.Language);
        Assert.Equal("Company.App.Models._2nd_level", location.Namespace);
    }

    [Fact]
    public void RootNamespaceが無ければプロジェクト名を識別子にならして使う()
    {
        var projectDir = Project("Lib", "My-Lib.Core.fsproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var location = NewFileLocation.For(projectDir, _root);

        Assert.Equal("F#", location.Project!.Language);
        Assert.Equal("My_Lib.Core", location.Namespace);
    }

    [Fact]
    public void ワークスペースの外へはプロジェクトを探しにいかない()
    {
        Project("", "Outer.csproj", "<Project />");
        var inner = Directory.CreateDirectory(Path.Combine(_root, "ws", "src")).FullName;

        Assert.Null(NewFileLocation.For(inner, Path.Combine(_root, "ws")).Project);
    }

    [Fact]
    public void CSharpのクラスは名前空間付きで_打った拡張子は重ねない()
    {
        var projectDir = Project("App", "App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        var location = NewFileLocation.For(projectDir, _root);
        var template = LoomoFileTemplates.Builtin.Single(t => t.Id == LoomoFileTemplates.CSharpClassId);

        var planned = Assert.Single(NewFileTemplatePlanner.Plan(template, "Customer.cs", location, out var error));

        Assert.Null(error);
        Assert.Equal(Path.Combine(projectDir, "Customer.cs"), planned.FullPath);
        Assert.Equal("namespace App;\n\npublic class Customer\n{\n}\n", planned.Content);
    }

    [Fact]
    public void Markdownに別の拡張子を打つとその名前の空のファイルになる()
    {
        var location = NewFileLocation.For(_root, _root);
        var markdown = LoomoFileTemplates.Builtin.Single(t => t.Id == LoomoFileTemplates.MarkdownId);

        var asIs = Assert.Single(NewFileTemplatePlanner.Plan(markdown, "notes.txt", location, out _));
        var md = Assert.Single(NewFileTemplatePlanner.Plan(markdown, "notes", location, out _));

        Assert.Equal((Path.Combine(_root, "notes.txt"), ""), (asIs.FullPath, asIs.Content));
        Assert.Equal((Path.Combine(_root, "notes.md"), "# notes\n"), (md.FullPath, md.Content));
    }

    [Fact]
    public void 名前が要るのに空なら理由を返す()
    {
        var template = LoomoFileTemplates.Builtin.Single(t => t.Id == LoomoFileTemplates.CSharpClassId);

        Assert.Empty(NewFileTemplatePlanner.Plan(template, "  ", NewFileLocation.For(_root, _root), out var error));
        Assert.Equal("名前を入力してください。", error);
    }

    [Fact]
    public void 自分のテンプレートはファイル名が形になり_下のフォルダーで分かれる()
    {
        var templates = Directory.CreateDirectory(Path.Combine(_root, "templates")).FullName;
        File.WriteAllText(Path.Combine(templates, "Controller.cs"), "namespace {{namespace}};\npublic class {{name}}Controller {}\n");
        Directory.CreateDirectory(Path.Combine(templates, "Web"));
        File.WriteAllText(Path.Combine(templates, "Web", "Page.html"), "<h1>{{name}}</h1>");
        File.WriteAllText(Path.Combine(templates, "README.md"), "説明");

        var loaded = LoomoFileTemplates.LoadUser(templates);

        Assert.Equal(new[] { ("Controller", "自分のテンプレート"), ("Page", "自分のテンプレート — Web") },
            loaded.Select(t => (t.Title, t.Group)).ToArray());
        var planned = Assert.Single(NewFileTemplatePlanner.Plan(loaded[0], "Orders", NewFileLocation.For(_root, _root), out _));
        Assert.Equal(Path.Combine(_root, "Orders.cs"), planned.FullPath);
        Assert.Equal("namespace ;\npublic class OrdersController {}\n", planned.Content);
    }

    // ===== Visual Studio =====

    private const string VsClassTemplate = """
        <?xml version="1.0" encoding="utf-8"?>
        <VSTemplate Version="3.0.0" Type="Item" xmlns="http://schemas.microsoft.com/developer/vstemplate/2005">
          <TemplateData>
            <Name Package="{FAE04EC1-301F-11d3-BF4B-00C04F79EFBC}" ID="2245" />
            <TemplateID>Microsoft.CSharp.Class</TemplateID>
            <ProjectType>CSharp</ProjectType>
            <DefaultName>Class.cs</DefaultName>
          </TemplateData>
          <TemplateContent>
            <ProjectItem ReplaceParameters="true">Class.cs</ProjectItem>
          </TemplateContent>
        </VSTemplate>
        """;

    private const string VsClassBody =
        "using System;\n$if$ ($targetframeworkversion$ >= 3.5)using System.Linq;\n$endif$$if$ ($targetframeworkversion$ >= 9.0)using Future;\n$endif$\nnamespace $rootnamespace$\n{\n    class $safeitemrootname$\n    {\n    }\n}\n";

    private string WriteVsTemplate(string folder, string vstemplate, params (string Name, string Content)[] files)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "vs", folder)).FullName;
        File.WriteAllText(Path.Combine(directory, "T.vstemplate"), vstemplate.Trim());
        foreach (var (name, content) in files)
            File.WriteAllText(Path.Combine(directory, name), content);
        return directory;
    }

    [Fact]
    public void VSのクラスは打った名前で作り_ifと値を置き換える()
    {
        WriteVsTemplate(Path.Combine("CSharp", "1041", "Class"), VsClassTemplate, ("Class.cs", VsClassBody));
        WriteVsTemplate(Path.Combine("CSharp", "1033", "Class"), VsClassTemplate, ("Class.cs", VsClassBody));
        var projectDir = Project("App", "App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var template = Assert.Single(VisualStudioItemTemplates.Load([Path.Combine(_root, "vs")]));
        var planned = Assert.Single(NewFileTemplatePlanner.Plan(template, "Order Line", NewFileLocation.For(projectDir, _root), out _));

        // 名前が VS の DLL のリソースを指すときは DefaultName（拡張子付き）から。言語違いの同じテンプレートは 1 つに束ねる。
        Assert.Equal(("Class.cs", "Visual Studio — C#", "C#"), (template.Title, template.Group, template.Language));
        Assert.Equal(Path.Combine(projectDir, "Order Line.cs"), planned.FullPath);
        Assert.Equal("using System;\nusing System.Linq;\n\nnamespace App\n{\n    class Order_Line\n    {\n    }\n}\n", planned.Content);
    }

    [Fact]
    public void VSの画面が要るテンプレートと中身の無いテンプレートは外す()
    {
        WriteVsTemplate("Wizard", VsClassTemplate.Replace("</TemplateContent>",
            "</TemplateContent><WizardExtension><Assembly>X</Assembly><FullClassName>Y</FullClassName></WizardExtension>"),
            ("Class.cs", VsClassBody));
        WriteVsTemplate("Missing", VsClassTemplate);

        Assert.Empty(VisualStudioItemTemplates.Load([Path.Combine(_root, "vs")]));
    }

    [Fact]
    public void VSの複数ファイルはTargetFileNameで名前を決め_置き換えない指定は守る()
    {
        const string xaml = """
            <VSTemplate Version="3.0.0" Type="Item" xmlns="http://schemas.microsoft.com/developer/vstemplate/2005">
              <TemplateData><Name>ユーザー コントロール</Name><ProjectType>CSharp</ProjectType><DefaultName>UserControl.xaml</DefaultName></TemplateData>
              <TemplateContent>
                <ProjectItem ReplaceParameters="true" TargetFileName="$fileinputname$.xaml">UserControl.xaml</ProjectItem>
                <ProjectItem ReplaceParameters="true" TargetFileName="$fileinputname$.xaml.cs">UserControl.xaml.cs</ProjectItem>
                <ProjectItem ReplaceParameters="false">logo.txt</ProjectItem>
              </TemplateContent>
            </VSTemplate>
            """;
        WriteVsTemplate("UserControl", xaml,
            ("UserControl.xaml", "<UserControl x:Class=\"$rootnamespace$.$safeitemname$\" />"),
            ("UserControl.xaml.cs", "partial class $safeitemname$ {}"),
            ("logo.txt", "$keep$"));

        var template = Assert.Single(VisualStudioItemTemplates.Load([Path.Combine(_root, "vs")]));
        var planned = NewFileTemplatePlanner.Plan(template, "Badge", NewFileLocation.For(_root, _root), out _);

        Assert.Equal("ユーザー コントロール", template.Title);
        Assert.Equal(new[] { "Badge.xaml", "Badge.xaml.cs", "logo.txt" }, planned.Select(p => Path.GetFileName(p.FullPath)).ToArray());
        // プロジェクトの外では、VS のテンプレートの名前空間を作成先のフォルダー名で埋める。
        Assert.Equal($"<UserControl x:Class=\"{DotNetProjectLocator.ToIdentifier(Path.GetFileName(_root))}.Badge\" />", planned[0].Content);
        Assert.Equal("partial class Badge {}", planned[1].Content);
        Assert.Equal("$keep$", planned[2].Content);
    }

    // ===== Rider =====

    private const string RiderSettings = """
        <wpf:ResourceDictionary xml:space="preserve" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:s="clr-namespace:System;assembly=mscorlib" xmlns:ss="urn:shemas-jetbrains-com:settings-storage-xaml" xmlns:wpf="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
        	<s:Boolean x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=A1/@KeyIndexDefined">True</s:Boolean>
        	<s:Boolean x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=A1/Applicability/=File/@EntryIndexedValue">True</s:Boolean>
        	<s:String x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=A1/CustomProperties/=Extension/@EntryIndexedValue">cs</s:String>
        	<s:String x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=A1/CustomProperties/=FileName/@EntryIndexedValue">Service</s:String>
        	<s:String x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=A1/Description/@EntryValue">サービス</s:String>
        	<s:String x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=A1/Field/=NS/Expression/@EntryValue">fileDefaultNamespace()</s:String>
        	<s:String x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=A1/Field/=CLS/Expression/@EntryValue">getFileNameWithoutExtension()</s:String>
        	<s:String x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=A1/Text/@EntryValue">namespace $NS$;
        public sealed class $CLS$ { $END$ } // $$</s:String>
        	<s:Boolean x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=B2/@KeyIndexDefined">True</s:Boolean>
        	<s:String x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=B2/Shortcut/@EntryValue">prop</s:String>
        	<s:String x:Key="/Default/PatternsAndTemplates/LiveTemplates/Template/=B2/Text/@EntryValue">public int $NAME$ { get; set; }</s:String>
        </wpf:ResourceDictionary>
        """;

    [Fact]
    public void Riderの設定からファイルテンプレートだけを読み_欄の式で置き換える()
    {
        var settings = Path.Combine(_root, "App.sln.DotSettings");
        File.WriteAllText(settings, RiderSettings);
        var projectDir = Project("App", "App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        var template = Assert.Single(RiderFileTemplates.LoadFrom([settings]));
        var planned = Assert.Single(NewFileTemplatePlanner.Plan(template, "Mailer", NewFileLocation.For(projectDir, _root), out _));

        Assert.Equal(("サービス", "Rider", "C#"), (template.Title, template.Group, template.Language));
        Assert.Equal(Path.Combine(projectDir, "Mailer.cs"), planned.FullPath);
        Assert.Equal("namespace App;\npublic sealed class Mailer {  } // $", planned.Content.Replace("\r", ""));
        Assert.Contains(settings, RiderFileTemplates.SolutionSettingsFiles(projectDir));
    }

    // ===== dotnet new =====

    private const string DotnetNewList = """
これらのテンプレートは、入力: --type='item' と一致しました

テンプレート名                                短い名前                      言語        タグ                      
--------------------------------------------  ----------------------------  ----------  --------------------------
API コントローラー                            apicontroller                 [C#]        Web/ASP.NET               
dotnet gitattributes ファイル                 gitattributes,.gitattributes              Config                    
dotnet gitignore ファイル                     gitignore,.gitignore                      Config                    
dotnet ローカル ツール マニフェスト ファイル  tool-manifest                             Config                    
EditorConfig ファイル                         editorconfig,.editorconfig                Config                    
MSBuild Directory.Packages.props ファイル     packagesprops                             MSBuild/packages/props/CPM
MSTest テスト クラス                          mstest-class                  [C#],F#,VB  Test/MSTest               

""";

    [Fact]
    public void dotnet_newの表を見た目の幅で読む()
    {
        var templates = DotnetNewTemplates.ParseList(DotnetNewList);

        Assert.Equal(new[] { "apicontroller", "gitattributes", "gitignore", "tool-manifest", "editorconfig", "packagesprops", "mstest-class" },
            templates.Select(t => t.DotnetShortName).ToArray());
        var api = templates[0];
        Assert.Equal(("API コントローラー", "C#", true), (api.Title, api.Language, api.NeedsName));
        Assert.Equal("dotnet ローカル ツール マニフェスト ファイル", templates[3].Title);
        Assert.False(templates[2].NeedsName); // Config は名前が決まっている
        Assert.False(templates[5].NeedsName); // MSBuild も
        Assert.Equal(new[] { "C#", "F#", "VB" }, templates[6].DotnetLanguages);
        Assert.True(templates[6].NeedsName);
    }

    // ===== 作成と取り消し =====

    [Fact]
    public async Task 作ったファイルはCtrlZの1手で途中のフォルダーごと消える()
    {
        const string twoFiles = """
            <VSTemplate Version="3.0.0" Type="Item" xmlns="http://schemas.microsoft.com/developer/vstemplate/2005">
              <TemplateData><Name>二つ</Name><ProjectType>CSharp</ProjectType></TemplateData>
              <TemplateContent>
                <Folder Name="Sub" TargetFolderName="Sub">
                  <ProjectItem ReplaceParameters="true" TargetFileName="$fileinputname$A.cs">A.cs</ProjectItem>
                  <ProjectItem ReplaceParameters="true" TargetFileName="$fileinputname$B.cs">B.cs</ProjectItem>
                </Folder>
              </TemplateContent>
            </VSTemplate>
            """;
        var directory = WriteVsTemplate("Two", twoFiles);
        Directory.CreateDirectory(Path.Combine(directory, "Sub"));
        File.WriteAllText(Path.Combine(directory, "Sub", "A.cs"), "a");
        File.WriteAllText(Path.Combine(directory, "Sub", "B.cs"), "b");
        var template = Assert.Single(VisualStudioItemTemplates.Load([Path.Combine(_root, "vs")]));
        var target = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        var history = new FileOperationHistory();
        var commands = FolderTreeCommandHandler.Unconfined(new WorkspaceService(), history);

        var creation = await NewFileTemplateCreator.CreateAsync(
            template, "X", NewFileLocation.For(target, target), commands, CancellationToken.None);

        Assert.Equal(new[] { "XA.cs", "XB.cs" }, creation.Created.Select(Path.GetFileName).ToArray());
        Assert.True(File.Exists(Path.Combine(target, "Sub", "XA.cs")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => NewFileTemplateCreator.CreateAsync(
            template, "X", NewFileLocation.For(target, target), commands, CancellationToken.None));

        history.Undo();

        Assert.False(Directory.Exists(Path.Combine(target, "Sub")));
    }

    [Fact]
    public void FSharpのファイルはfsprojのコンパイル順の最後に足す()
    {
        var projectDir = Project("Fs", "Fs.fsproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <ItemGroup>\r\n    <Compile Include=\"A.fs\" />\r\n    <Compile Include=\"Program.fs\" />\r\n  </ItemGroup>\r\n</Project>\r\n");
        var fsproj = Path.Combine(projectDir, "Fs.fsproj");

        var added = FSharpCompileOrder.Append(fsproj, [Path.Combine(projectDir, "Domain", "Order.fs"), Path.Combine(projectDir, "A.fs")]);

        Assert.Equal(new[] { @"Domain\Order.fs" }, added);
        Assert.Equal(
            "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <ItemGroup>\r\n    <Compile Include=\"A.fs\" />\r\n    <Compile Include=\"Program.fs\" />\r\n    <Compile Include=\"Domain\\Order.fs\" />\r\n  </ItemGroup>\r\n</Project>\r\n",
            File.ReadAllText(fsproj));
    }

    // ===== 自分のテンプレート：フォルダー 1 つで 1 セット =====

    private string Sources(params (string Name, byte[] Bytes)[] files)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
        foreach (var (name, bytes) in files)
        {
            var path = Path.Combine(directory, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        return directory;
    }

    private static byte[] Utf8(string text) => System.Text.Encoding.UTF8.GetBytes(text);

    [Fact]
    public async Task 保存したセットは欄を聞いて一度に作られ_CtrlZの1手で消える()
    {
        var sjis = sk0ya.Loomo.Core.Files.TextFileEncoding.ShiftJis;
        byte[] binary = [0x50, 0x4B, 0, 1, 2, 0xFF];
        var source = Sources(("2026-11_売上.csv", sjis.GetBytes("対象月,2026-11\r\n")), ("2026-11.xlsx", binary), ("固定.txt", sjis.GetBytes("そのまま")));
        var templates = Path.Combine(_root, "templates");
        Directory.CreateDirectory(templates);

        TemplateMaker.Save("月報セット", TemplateMaker.ReadSources(Directory.GetFiles(source)),
            [new TemplateReplacement("2026-11", "年月")], templates);

        var template = Assert.Single(LoomoFileTemplates.LoadUser(templates));
        Assert.Equal(("月報セット", "自分のテンプレート", false), (template.Title, template.Group, template.NeedsName));
        Assert.Equal(["年月"], template.Fields);
        var target = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
        var history = new FileOperationHistory();
        await NewFileTemplateCreator.CreateAsync(template.Fill(new Dictionary<string, string> { ["年月"] = "2026-12" }), "",
            NewFileLocation.For(target, target), FolderTreeCommandHandler.Unconfined(new WorkspaceService(), history), CancellationToken.None);

        Assert.Equal(sjis.GetBytes("対象月,2026-12\r\n"), File.ReadAllBytes(Path.Combine(target, "2026-12_売上.csv")));
        Assert.Equal(binary, File.ReadAllBytes(Path.Combine(target, "2026-12.xlsx")));
        Assert.Equal(sjis.GetBytes("そのまま"), File.ReadAllBytes(Path.Combine(target, "固定.txt")));
        Assert.True(File.Exists(Path.Combine(source, "2026-11.xlsx")));

        history.Undo();
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }

    [Fact]
    public void フォルダーは名前ごと入り_元からある二重の中かっこは欄にならない()
    {
        var source = Sources((@"Orders\Orders.vue", Utf8("<p>{{ title }}</p> Orders")));
        var templates = Directory.CreateDirectory(Path.Combine(_root, "templates")).FullName;

        TemplateMaker.Save("画面", TemplateMaker.ReadSources([Path.Combine(source, "Orders"), Path.Combine(source, "Orders", "Orders.vue")]),
            [new TemplateReplacement("Orders", "画面名")], templates);

        var template = Assert.Single(LoomoFileTemplates.LoadUser(templates)).Fill(new Dictionary<string, string> { ["画面名"] = "Items" });
        var planned = Assert.Single(NewFileTemplatePlanner.Plan(template, "", NewFileLocation.For(_root, _root), out var error));
        Assert.Null(error);
        Assert.Equal(["画面名"], template.Fields);
        Assert.Equal(Path.Combine(_root, "Items", "Items.vue"), planned.FullPath);
        Assert.Equal("<p>{{ title }}</p> Items", planned.Content);
    }

    [Theory]
    [InlineData("a", "2026-11 11", "{{年月}} {{月}}")]
    [InlineData("b", "年 11", "年 {{月}}")]
    public void 文字を欄に変えるのは1回だけで_長い方を先に見る(string _, string text, string expected)
        => Assert.Equal(expected, TemplateMaker.Apply(text, [new("11", "月"), new("2026-11", "年月"), new("月", "x")]));

    [Fact]
    public void ファイル名を分けてしまう値と_同じ名前になる値は断る()
    {
        var templates = Path.Combine(_root, "templates");
        var set = Directory.CreateDirectory(Path.Combine(templates, "セット")).FullName;
        File.WriteAllText(Path.Combine(set, "template.json"), "{}");
        File.WriteAllText(Path.Combine(set, "{{甲}}.txt"), "${{ secrets }}");
        File.WriteAllText(Path.Combine(set, "{{乙}}.txt"), "{{date}}");
        var template = Assert.Single(LoomoFileTemplates.LoadUser(templates));
        var location = NewFileLocation.For(_root, _root);

        Assert.Equal(new[] { "乙", "甲" }.Order(), template.Fields.Order());
        Assert.Empty(NewFileTemplatePlanner.Plan(template.Fill(new Dictionary<string, string> { ["甲"] = "a/b", ["乙"] = "c" }), "", location, out var split));
        Assert.Contains("使えない文字", split);
        Assert.Empty(NewFileTemplatePlanner.Plan(template.Fill(new Dictionary<string, string> { ["甲"] = "a", ["乙"] = "A" }), "", location, out var same));
        Assert.Contains("2 つ", same);
    }

    [Fact]
    public void 壊れたtemplateJsonは一覧に残して理由を出す_案内にも載る()
    {
        var templates = Path.Combine(_root, "templates");
        var set = Directory.CreateDirectory(Path.Combine(templates, "分類", "壊れ")).FullName;
        File.WriteAllText(Path.Combine(set, "template.json"), "{ \"fields\": \"年月\" }");
        File.WriteAllText(Path.Combine(templates, "分類", "Controller.cs"), "class {{name}};");

        var loaded = LoomoFileTemplates.LoadUser(templates);

        Assert.Equal(["Controller", "壊れ"], loaded.Select(t => t.Title).Order());
        var broken = loaded.Single(t => t.Title == "壊れ");
        Assert.Equal("自分のテンプレート — 分類", broken.Group);
        Assert.Empty(NewFileTemplatePlanner.Plan(broken, "", NewFileLocation.For(_root, _root), out var error));
        Assert.Contains("fields", error);
        Assert.Contains("BROKEN", TemplateGuide.Text(templates));
        Assert.Contains("{{年月}}", TemplateGuide.Text(templates));
    }

    [Fact]
    public void 保存の窓は無い文字と同じ名前を知らせ_書きかけの行では保存しない()
    {
        var templates = Directory.CreateDirectory(Path.Combine(_root, "templates")).FullName;
        Directory.CreateDirectory(Path.Combine(templates, "週報"));
        var sut = new SaveTemplateDialogViewModel(
            TemplateMaker.ReadSources([Path.Combine(Sources(("2026-11.md", Utf8("x"))), "2026-11.md")]), "週報", templates);
        Assert.Contains("もうあります", sut.ErrorText);

        sut.Title = "月報";
        sut.Replacements[0].From = "2025";
        Assert.Contains("どのファイルにも", sut.Replacements[0].Problem);
        Assert.Equal(2, sut.Replacements.Count);
        sut.Replacements[0].From = "2026-11";
        sut.SaveCommand.Execute(null);
        Assert.Contains("書きかけ", sut.ErrorText);

        sut.Replacements[0].Field = "年月";
        Assert.Equal("{{年月}}.md", sut.Files[0].Name);
        sut.SaveCommand.Execute(null);
        Assert.Equal("月報", sut.SavedTitle);
        Assert.True(File.Exists(Path.Combine(templates, "月報", "{{年月}}.md")));
        Assert.Equal(2, Directory.GetDirectories(templates).Length);
    }

    [Fact]
    public async Task 新規ファイルの窓は欄が空なら作らず_どの欄かを言う()
    {
        var templates = Path.Combine(_root, "templates");
        var set = Directory.CreateDirectory(Path.Combine(templates, "月報")).FullName;
        File.WriteAllText(Path.Combine(set, "template.json"), "{ \"fields\": [\"年月\"] }");
        File.WriteAllText(Path.Combine(set, "{{年月}}.md"), "{{年月}}");
        NewFileTemplate? used = null;
        var sut = new NewFileDialogViewModel(new NewFileDialogRequest(NewFileLocation.For(_root, _root), "work",
            (template, _, _) => { used = template; return Task.FromResult(new NewFileCreation([], null)); }), templates);
        sut.Name = "bad:name";
        sut.SelectedTemplate = sut.TemplatesView.Cast<NewFileTemplate>().Single(t => t.Title == "月報");

        Assert.False(sut.ShowName);
        await sut.CreateCommand.ExecuteAsync(null);
        Assert.Null(used);
        Assert.Contains("「年月」", sut.ErrorText);

        sut.Fields[0].Value = "2026-12";
        Assert.Equal(@"work\2026-12.md", sut.PreviewPaths);
        await sut.CreateCommand.ExecuteAsync(null);
        Assert.NotNull(used);
    }

    [Fact]
    public void 裏の一覧が読めても_選択と入力中の欄はそのまま()
    {
        var templates = Path.Combine(_root, "templates");
        var set = Directory.CreateDirectory(Path.Combine(templates, "月報")).FullName;
        File.WriteAllText(Path.Combine(set, "template.json"), "{ \"fields\": [\"年月\"] }");
        File.WriteAllText(Path.Combine(set, "{{年月}}.md"), "");
        NewFileTemplate Dotnet(string id) => new() { Id = id, Title = id, Group = "dotnet new", Source = NewFileTemplateSource.DotnetNew, DotnetShortName = id };
        RunSta(() =>
        {
            var sut = new NewFileDialogViewModel(new NewFileDialogRequest(NewFileLocation.For(_root, _root), "work",
                (_, _, _) => Task.FromResult(new NewFileCreation([], null))), templates);
            // 実物の一覧と同じ結び方：入れ替わりで ListBox が選択を外すと VM にも null が来る。
            var list = new ListBox { ItemsSource = sut.TemplatesView };
            list.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty,
                new System.Windows.Data.Binding(nameof(sut.SelectedTemplate)) { Source = sut, Mode = System.Windows.Data.BindingMode.TwoWay });
            sut.SelectedTemplate = sut.TemplatesView.Cast<NewFileTemplate>().Single(t => t.Title == "月報");
            var field = sut.Fields[0];
            field.Value = "2026-12";
            var changes = 0;
            sut.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(sut.SelectedTemplate) ? 1 : 0;

            sut.SetTemplates(NewFileTemplateSource.DotnetNew, [Dotnet("a"), Dotnet("b")]);
            sut.SetTemplates(NewFileTemplateSource.DotnetNew, [Dotnet("b"), Dotnet("c"), Dotnet("a")]);

            Assert.Equal(0, changes);
            Assert.Same(field, sut.Fields[0]);
            Assert.Equal(["b", "c", "a"], sut.TemplatesView.Cast<NewFileTemplate>()
                .Where(t => t.Source == NewFileTemplateSource.DotnetNew).Select(t => t.Id));
        });
    }

    [Theory]
    [InlineData(System.Windows.Input.Key.Z, System.Windows.Input.ModifierKeys.Control, true)]
    [InlineData(System.Windows.Input.Key.Z, System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift, false)]
    [InlineData(System.Windows.Input.Key.Y, System.Windows.Input.ModifierKeys.Control, false)]
    public void ツリーのCtrlZは元に戻す_ShiftかYならやり直す(
        System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers, bool undo)
        => Assert.Equal(undo, FolderTreeKeyboardController.IsUndo(key, modifiers));

    // ===== 右クリック「新規作成 ▸」 =====

    [Fact]
    public async Task CSharpのプロジェクトの中では新規作成にCSharpのひな形が並ぶ()
    {
        var projectDir = Project("App", "App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        Directory.CreateDirectory(Path.Combine(_root, "docs"));
        var workspace = new WorkspaceService();
        var sut = new FolderTreeViewModel(workspace,
            new FolderTreeCommandHandler(workspace, new FileOperationHistory()), new FolderTreeQuery());
        sut.LoadRoot(_root);
        await sut.WhenTreeLoadedAsync();
        var app = sut.Nodes.Single(n => n.Name == "App");
        var docs = sut.Nodes.Single(n => n.Name == "docs");
        string? requested = null;

        RunSta(() =>
        {
            var menu = new ContextMenu();
            var newMenu = new MenuItem { Header = "新規作成", Uid = "NewMenu", Tag = "AutoGroup" };
            newMenu.Items.Add(new MenuItem { Header = "新規ファイル…" });
            menu.Items.Add(newMenu);

            FileContextMenuPresenter.PrepareFolderTreeMenu(menu, sut, app, [app], id => requested = id);
            FileContextMenuPresenter.PrepareFolderTreeMenu(menu, sut, app, [app], id => requested = id);

            var headers = newMenu.Items.OfType<MenuItem>().Select(i => (string)i.Header).ToArray();
            Assert.Equal(new[] { "新規ファイル…", "C# クラス…", "C# インターフェース…", "C# レコード…", "C# 列挙型…", "C# 構造体…" }, headers);
            newMenu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "C# クラス…")
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            FileContextMenuPresenter.PrepareFolderTreeMenu(menu, sut, docs, [docs], id => requested = id);
            Assert.Single(newMenu.Items);
        });

        Assert.Equal(LoomoFileTemplates.CSharpClassId, requested);
    }

    private static void RunSta(Action body)
    {
        Exception? ex = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { ex = e; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (ex is not null) throw ex;
    }
}
