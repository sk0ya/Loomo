using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

public class KeyboardCommandGateTests
{
    private static KeyboardGateState State(bool editorFocused = false, PaneKind? tabPane = null, bool csharp = false,
        bool browser = false, bool palette = false, bool? vim = null)
        => new(palette, editorFocused, browser, tabPane, csharp, vim);

    [Fact]
    public void 保存はエディタにフォーカスがあるときだけ()
    {
        Assert.True(KeyboardCommandGate.CanExecute("editor.save", State(editorFocused: true)));
        Assert.False(KeyboardCommandGate.CanExecute("editor.save", State(tabPane: PaneKind.Terminal)));
    }

    [Fact]
    public void ページを動かすブラウザのコマンドはブラウザにフォーカスがあるときだけ_写すだけならどこからでも()
    {
        Assert.False(KeyboardCommandGate.CanExecute("browser.back", State(browser: true, editorFocused: true, tabPane: PaneKind.Editor)));
        Assert.True(KeyboardCommandGate.CanExecute("browser.back", State(browser: true, tabPane: PaneKind.Browser)));
        Assert.True(KeyboardCommandGate.CanExecute("browser.copyUrl", State(browser: true, tabPane: PaneKind.Editor)));
        Assert.False(KeyboardCommandGate.CanExecute("browser.copyUrl", State()));
    }

    [Fact]
    public void 番号のタブはタブを持つペインにフォーカスがあるときだけ()
    {
        Assert.True(KeyboardCommandGate.CanExecute("tab.goto3", State(tabPane: PaneKind.Terminal)));
        Assert.False(KeyboardCommandGate.CanExecute("tab.goto3", State()));
    }

    [Fact]
    public void CSharpの構造編集はCSharpのエディタにフォーカスがあるときだけ()
    {
        const string id = "editor.csharp.structure.moveUp";
        Assert.True(KeyboardCommandGate.CanExecute(id, State(editorFocused: true, csharp: true)));
        Assert.False(KeyboardCommandGate.CanExecute(id, State(csharp: true, tabPane: PaneKind.Terminal)));
        Assert.False(KeyboardCommandGate.CanExecute(id, State(editorFocused: true)));
    }

    [Fact]
    public void パレットの検索対象の切替はパレットの中だけ()
    {
        Assert.True(KeyboardCommandGate.CanExecute("palette.nextScope", State(palette: true)));
        Assert.False(KeyboardCommandGate.CanExecute("palette.nextScope", State()));
    }
}
