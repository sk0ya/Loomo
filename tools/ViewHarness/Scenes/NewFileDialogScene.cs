using System.IO;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>新規ファイルの窓（テンプレートの一覧・名前・作られるファイルのプレビュー）。作成先は一時フォルダーの
/// C# プロジェクト（App.csproj の Models フォルダー）。dotnet new・VS の一覧は前に覚えた分があればそれが出る
/// （読み直しはしない＝ハーネスはデータを書かない）。2026-12-05。</summary>
public sealed class NewFileDialogScene : IScene
{
    private NewFileDialogViewModel? _vm;

    public string Name => "new-file-dialog";
    public string Description => "新規ファイルの窓（C# プロジェクトの中・名前・長い名前・既にある・絞り込み・dotnet new）";
    public Size Size => new(820, 560);

    public FrameworkElement Build()
    {
        _vm = new NewFileDialogViewModel(NewFileDialogSceneSupport.Request(fixedTemplateId: null));
        return NewFileDialog.CreateContentForPreview(_vm);
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("typed", () => _vm!.Name = "Customer"),
        new SceneStep("long-name", () => _vm!.Name = "CustomerOrderLineItemDiscountCalculationPolicyRepositoryFactory"),
        new SceneStep("exists", () => _vm!.Name = "Existing"),
        new SceneStep("filter-md", () => { _vm!.Name = "notes"; _vm.Filter = "markdown"; }),
        new SceneStep("filter-none", () => _vm!.Filter = "存在しないテンプレート"),
        new SceneStep("dotnet", () =>
        {
            _vm!.Filter = "dotnet";
            _vm.Name = "OrderTests";
        }),
        new SceneStep("empty-name-error", () => { _vm!.Filter = ""; _vm.Name = "bad:name"; }),
    ];
}

/// <summary>右クリック「新規作成 ▸ C# クラス…」から開いた、名前だけ聞く形。</summary>
public sealed class NewFileDialogCompactScene : IScene
{
    private NewFileDialogViewModel? _vm;

    public string Name => "new-file-dialog-compact";
    public string Description => "新規ファイルの窓：名前だけ聞く形（C# クラス…・F# モジュール…から）";
    public Size Size => new(560, 420);

    public FrameworkElement Build()
    {
        _vm = new NewFileDialogViewModel(NewFileDialogSceneSupport.Request(LoomoFileTemplates.CSharpClassId));
        return NewFileDialog.CreateContentForPreview(_vm);
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("typed", () => _vm!.Name = "Customer"),
        new SceneStep("exists", () => _vm!.Name = "Existing"),
    ];
}

internal static class NewFileDialogSceneSupport
{
    public static NewFileDialogRequest Request(string? fixedTemplateId)
    {
        var root = Path.Combine(Path.GetTempPath(), "loomo-viewharness-newfile");
        var project = Directory.CreateDirectory(Path.Combine(root, "Shop.Web")).FullName;
        File.WriteAllText(Path.Combine(project, "Shop.Web.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><RootNamespace>Shop.Web</RootNamespace></PropertyGroup></Project>");
        var models = Directory.CreateDirectory(Path.Combine(project, "Models")).FullName;
        File.WriteAllText(Path.Combine(models, "Existing.cs"), "");
        var location = NewFileLocation.For(models, root);
        return new NewFileDialogRequest(
            location,
            @"Shop.Web\Models",
            (_, _, _) => Task.FromResult(new NewFileCreation([], null)),
            fixedTemplateId);
    }
}

/// <summary>選んだファイルを自分のテンプレートにする窓（§3）。元のファイルは作り物で、保存先は空の一時フォルダー。</summary>
public sealed class SaveTemplateDialogScene : IScene
{
    private SaveTemplateDialogViewModel? _vm;

    public string Name => "save-template-dialog";
    public string Description => "テンプレートとして保存（開いた直後・欄を登録・見つからない・もうある名前・長い名前）";
    public Size Size => new(820, 600);

    public FrameworkElement Build()
    {
        var root = Path.Combine(Path.GetTempPath(), "loomo-viewharness-templates");
        Directory.CreateDirectory(Path.Combine(root, "週報"));
        static TemplateSourceFile Source(string path, string text)
            => new(path, System.Text.Encoding.UTF8.GetBytes(text), sk0ya.Loomo.Core.Files.TextFileEncoding.Decode(System.Text.Encoding.UTF8.GetBytes(text)));
        _vm = new SaveTemplateDialogViewModel(
            [
                Source("2026-11_売上.tsv", "対象月\t2026-11\n品目\t金額\n"),
                Source("2026-11_経費.tsv", "対象月\t2026-11\n科目\t金額\n"),
                Source(@"資料\2026-11_とても長い名前の説明資料とその補足をまとめた一覧.md", "# 2026-11 の資料\n"),
            ], "", root);
        return SaveTemplateDialog.CreateContentForPreview(_vm);
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("filled", () =>
        {
            _vm!.Title = "月報セット";
            _vm.Replacements[0].From = "2026-11";
            _vm.Replacements[0].Field = "年月";
        }),
        new SceneStep("not-found", () => _vm!.Replacements[1].From = "2025-01"),
        new SceneStep("exists", () => _vm!.Title = "週報"),
        new SceneStep("empty-title-error", () =>
        {
            _vm!.Title = "";
            _vm.SaveCommand.Execute(null);
        }),
    ];
}

/// <summary>新規ファイルの窓で、フォルダーのテンプレート（月報セット）を選んだところ。人のテンプレートは読まず、作り物を見せる。</summary>
public sealed class NewFileDialogFieldsScene : IScene
{
    private NewFileDialogViewModel? _vm;

    public string Name => "new-file-dialog-fields";
    public string Description => "新規ファイルの窓：自分のテンプレートの欄（空・記入・未記入で作成・使えない文字）";
    public Size Size => new(820, 560);

    public FrameworkElement Build()
    {
        var root = Path.Combine(Path.GetTempPath(), "loomo-viewharness-usertemplates");
        var set = Directory.CreateDirectory(Path.Combine(root, "月報セット")).FullName;
        File.WriteAllText(Path.Combine(set, "template.json"), "{ \"title\": \"月報セット\", \"fields\": [\"年月\", \"担当\"] }");
        File.WriteAllText(Path.Combine(set, "{{年月}}_売上.tsv"), "対象月\t{{年月}}\n担当\t{{担当}}\n");
        File.WriteAllText(Path.Combine(set, "{{年月}}_経費.tsv"), "対象月\t{{年月}}\n");
        _vm = new NewFileDialogViewModel(NewFileDialogSceneSupport.Request(fixedTemplateId: null), root);
        _vm.SelectedTemplate = _vm.TemplatesView.Cast<NewFileTemplate>().First(template => template.Title == "月報セット");
        return NewFileDialog.CreateContentForPreview(_vm);
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("missing", () => _vm!.CreateCommand.Execute(null)),
        new SceneStep("filled", () => { _vm!.Fields[0].Value = "2026-12"; _vm.Fields[1].Value = "佐藤"; }),
        new SceneStep("bad-value", () => _vm!.Fields[0].Value = "2026/12"),
    ];
}
