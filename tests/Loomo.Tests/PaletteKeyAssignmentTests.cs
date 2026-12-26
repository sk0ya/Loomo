using System;
using System.IO;
using System.Linq;
using System.Windows.Input;
using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Settings;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>パレットの行から、その操作のキーを決める（§24.126）。</summary>
public class PaletteKeyAssignmentTests
{
    private static (KeybindingService Keys, string Path) NewService(LoomoSettings? settings = null)
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"loomo-settings-{Guid.NewGuid():N}.json");
        return (new KeybindingService(settings ?? new LoomoSettings(), new SettingsStore(path)), path);
    }

    private static string AnyCatalogId() => CommandCatalog.All.First().Id;

    [Fact]
    public void FreeKeys_AreUnusedAndNotAChordPrefix()
    {
        var (keys, path) = NewService();
        try
        {
            var free = keys.FreeKeys(5);
            Assert.Equal(5, free.Count);
            var firsts = keys.Effective.Values.Select(s => s.First).ToHashSet();
            Assert.All(free, k => Assert.DoesNotContain(k.First, firsts));
            Assert.All(free, k => Assert.Null(keys.CommandAt(k)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void FreeKeys_SkipAKeyOnceItIsAssigned()
    {
        var (keys, path) = NewService();
        try
        {
            var first = keys.FreeKeys(1).Single();
            keys.Rebind(AnyCatalogId(), first);
            Assert.DoesNotContain(first, keys.FreeKeys(3));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void CanBind_OnlyCatalogCommands()
    {
        var (keys, path) = NewService();
        try
        {
            Assert.True(keys.CanBind(AnyCatalogId()));
            Assert.False(keys.CanBind("palette.only.row"));
            Assert.False(keys.CanBind(null));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Note_SuggestsKeysOnlyForFrequentKeylessCommands()
    {
        var keyless = new PaletteCommand("ペイン", "何かする", () => { }, Id: "x");
        var withKey = keyless with { Shortcut = "Ctrl+Q" };
        var free = new[] { KeySequence.TryParse("Ctrl+Alt+1")!, KeySequence.TryParse("Ctrl+Alt+2")! };

        Assert.Null(PaletteKeyAssignment.Note(keyless, canBind: false, runCount: 9, free));
        Assert.Equal("", PaletteKeyAssignment.Note(keyless, canBind: true, runCount: PaletteKeyAssignment.SuggestAfterRuns - 1, free));
        Assert.Equal("", PaletteKeyAssignment.Note(withKey, canBind: true, runCount: 9, free));
        var note = PaletteKeyAssignment.Note(keyless, canBind: true, runCount: 7, free);
        Assert.Contains("7 回", note);
        Assert.Contains("Ctrl+Alt+1・Ctrl+Alt+2", note);
    }

    [Fact]
    public void Choices_AssignEachFreeKey_RemoveTheCurrent_AndOpenSettings()
    {
        var command = new PaletteCommand("ペイン", "何かする", () => { }, Shortcut: "Ctrl+Q", Id: "x");
        var free = new[] { KeySequence.TryParse("Ctrl+Alt+1")! };
        KeySequence? assigned = KeySequence.TryParse("F1");
        var settingsOpened = false;

        var rows = PaletteKeyAssignment.Choices(command, free, key => assigned = key, () => settingsOpened = true);

        Assert.Equal(new[] { "Ctrl+Alt+1 に替える", "いまのキー Ctrl+Q を外す", "キーボードショートカットの設定で決める…" }, rows.Select(r => r.Title));
        rows[0].Execute();
        Assert.Equal(free[0], assigned);
        rows[1].Execute();
        Assert.Null(assigned);
        rows[2].Execute();
        Assert.True(settingsOpened);
    }

    [Fact]
    public void Preview_MentionsCtrlEnterOnlyWhenBindable()
    {
        var command = new PaletteCommand("ペイン", "何かする", () => { }, Id: "x");
        Assert.DoesNotContain("Ctrl+Enter", PaletteCommandPreview.Create(command).Message);
        Assert.Contains("Ctrl+Enter でキーを割り当てる", PaletteCommandPreview.Create(command, "").Message);
        Assert.Contains("空いているのは", PaletteCommandPreview.Create(command, "空いているのは Ctrl+Alt+1").Message);
    }
}
