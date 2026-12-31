using System.IO;
using System.Reflection;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>エディタ等の設定画面の欄は、同じ名前の設定へ自動で結び付く。名前がずれて結び付かない欄を見つける。</summary>
public sealed class SettingsViewModelFieldTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("loomo-settings-vm-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void どの欄にも書き戻す先がある()
    {
        var fields = typeof(SettingsViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(p => p.CanWrite && p.Name != nameof(SettingsViewModel.Status)).Select(p => p.Name);
        Assert.Equal(fields.Order(), SettingsViewModel.Fields.Keys.Order());
    }

    [Fact]
    public void 欄を変えると設定とファイルへ入り_開き直すと欄に戻る()
    {
        var path = Path.Combine(_dir, "settings.json");
        var settings = new LoomoSettings();
        var vm = new SettingsViewModel(settings, new SettingsStore(path));
        var saved = 0;
        vm.Saved += () => saved++;

        vm.VimEnabled = true;
        vm.GitAutoFetch = false;
        vm.StickyLines = false;
        vm.TabWidth = 0;
        vm.ImagePasteDirectory = " assets ";
        vm.FormatOnSaveExcludedExtensions = "md, .json";

        Assert.Equal(6, saved);
        var loaded = new LoomoSettings();
        new SettingsStore(path).Load(loaded);
        Assert.True(loaded.Vim.Enabled);
        Assert.False(loaded.GitAutoFetch);
        Assert.False(loaded.Editor.StickyLines);
        Assert.Equal(2, loaded.Editor.TabWidth);
        Assert.Equal("assets", loaded.Editor.ImagePasteDirectory);
        Assert.Equal([".md", ".json"], loaded.Editor.FormatOnSaveExcludedExtensions);
        Assert.Equal(".md .json", new SettingsViewModel(loaded, new SettingsStore(path)).FormatOnSaveExcludedExtensions);
    }

    [Fact]
    public void 壊れた値と空の値は既定へ直し_参照は置き換えない()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """
            {"userTheme":" ","gitSessionMode":"","browserTabSleepMinutes":-5,"editor":{"tabWidth":0,"imagePasteFileName":null},
             "appearance":{"editorTheme":"","wingColumns":0},"mouseGestures":{"bindings":null},"lsp":{"dismissedPromptExtensions":[" .JAVA ",""]},
             "gitLayout":{"branchColumnWidth":-1,"commitDetailRatio":2,"logColumnWidths":{"Date":0,"Author":90}},
             "explorer":{"fileNestingPatterns":{"*.b":" x ","*.a":"y","*.c":""}},"browserScripts":[{"id":"other"},{"id":"browser.script.1"}]}
            """);
        var settings = new LoomoSettings();
        var (editor, patterns, bindings) = (settings.Editor, settings.Explorer.FileNestingPatterns, settings.MouseGestures.Bindings);
        new SettingsStore(path).Load(settings);

        Assert.Same(editor, settings.Editor);
        Assert.Same(patterns, settings.Explorer.FileNestingPatterns);
        Assert.Same(bindings, settings.MouseGestures.Bindings);
        Assert.Null(settings.UserTheme);
        Assert.Equal("History", settings.GitSessionMode);
        Assert.Equal(0, settings.BrowserTabSleepMinutes);
        Assert.Equal(2, editor.TabWidth);
        Assert.Equal("{filename}-{datetime}.png", editor.ImagePasteFileName);
        Assert.Equal("Dracula", settings.Appearance.EditorTheme);
        Assert.Equal(1, settings.Appearance.WingColumns);
        Assert.Equal(MouseGestureSettings.Defaults(), bindings);
        Assert.Equal([".java"], settings.Lsp.DismissedPromptExtensions);
        Assert.Null(settings.GitLayout.BranchColumnWidth);
        Assert.Null(settings.GitLayout.CommitDetailRatio);
        Assert.Equal(["Author"], settings.GitLayout.LogColumnWidths.Keys);
        Assert.Equal([new("*.b", "x"), new("*.a", "y")], patterns);
        Assert.Equal(["browser.script.1"], settings.BrowserScripts.Select(s => s.Id));
    }
}
