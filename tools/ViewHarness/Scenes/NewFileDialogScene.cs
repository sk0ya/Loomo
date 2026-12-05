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
