using System.IO;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.Lsp;
using sk0ya.Loomo.Services.Settings;
using Editor.Core.Lsp;

namespace sk0ya.Loomo.Tests;

/// <summary>別のプロセスが変えた設定を、動いている Loomo が取り込む（置き場を 2 つ作れば 2 つのプロセスと同じ）。</summary>
public sealed class SettingsReloadTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("loomo-reload-").FullName;
    private string Settings => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private (SettingsStore Store, LoomoSettings Settings) Open()
    {
        var store = new SettingsStore(Settings);
        var settings = new LoomoSettings();
        store.Load(settings);
        return (store, settings);
    }

    [Fact]
    public void 相手が変えた項目だけが入る()
    {
        var (writer, theirs) = Open();
        writer.Save(theirs);
        var (reader, mine) = Open();
        theirs.TrailVisible = false;
        theirs.Editor.TabWidth = 7;
        theirs.Keybindings.Overrides["a.b"] = "Ctrl+Alt+9";
        writer.Save(theirs);

        var changed = reader.Reload(mine);

        Assert.Equal(["editor", "keybindings", "trailVisible"], changed.Order());
        Assert.False(mine.TrailVisible);
        Assert.Equal(7, mine.Editor.TabWidth);
        Assert.Empty(reader.Reload(mine));
    }

    [Fact]
    public void 外した割り当てと消したアクセント色も入る()
    {
        var (writer, theirs) = Open();
        theirs.Keybindings.Overrides["a.b"] = "Ctrl+Alt+9";
        theirs.AccentColor = "#FF112233";
        writer.Save(theirs);
        var (reader, mine) = Open();
        theirs.Keybindings.Overrides.Clear();
        theirs.AccentColor = null;
        writer.Save(theirs);

        reader.Reload(mine);

        Assert.Empty(mine.Keybindings.Overrides);
        Assert.Null(mine.AccentColor);
    }

    [Fact]
    public void 自分の書き込みでは何も変わったことにならない()
    {
        var (store, settings) = Open();
        settings.TrailVisible = false;
        store.Save(settings);
        Assert.Empty(store.Reload(settings));
    }

    [Fact]
    public void まだ書いていない自分の変更は残る()
    {
        var (writer, theirs) = Open();
        writer.Save(theirs);
        var (reader, mine) = Open();
        mine.Editor.TabWidth = 3;
        theirs.TrailVisible = false;
        writer.Save(theirs);

        reader.Reload(mine);
        reader.Save(mine);

        var (_, last) = Open();
        Assert.Equal(3, last.Editor.TabWidth);
        Assert.False(last.TrailVisible);
    }

    [Fact]
    public void 言語サーバーの割り当ては変わった拡張子だけ知らせる()
    {
        var path = Path.Combine(_dir, "lsp-servers.json");
        var reader = new LspServerTable(path);
        var changed = new List<string>();
        reader.Changed += changed.Add;

        new LspServerTable(path).Set(".zig", new LspServerDef("my-zls", [], "zig"));
        reader.Reload();
        reader.Reload();

        Assert.Equal([".zig"], changed);
        Assert.Equal("my-zls", reader.GetForExtension(".zig")!.Executable);
    }
}
