using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.Settings;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>設定のテーマ欄（1 行＋ポップアップ）：試着・決定・取り消し・絞り込み。</summary>
public sealed class ThemeFieldTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"loomo-theme-field-{Guid.NewGuid():N}.json");
    private readonly LoomoSettings _settings = new();
    private readonly AppearanceViewModel _appearance;

    public ThemeFieldTests() =>
        _appearance = new AppearanceViewModel(_settings, new SettingsStore(_path), new ThemeManager(), new UiFontManager());

    public void Dispose() => File.Delete(_path);

    private LoomoSettings Saved()
    {
        var loaded = new LoomoSettings();
        new SettingsStore(_path).Load(loaded);
        return loaded;
    }

    [Theory]
    [InlineData(CustomThemeKind.Editor)]
    [InlineData(CustomThemeKind.Terminal)]
    [InlineData(CustomThemeKind.Preview)]
    public void 試して決めずに閉じると開く前へ戻る(CustomThemeKind kind)
    {
        var field = FieldOf(kind);
        var before = field.Selected;
        field.IsOpen = true;
        Assert.Same(before, field.Highlighted);

        var other = field.Choices.First(c => c != before);
        field.Highlighted = other;
        Assert.Same(other, field.Selected);
        field.IsOpen = false;

        Assert.Same(before, field.Selected);
        Assert.Equal(before.Key, KeyOf(Saved(), kind));
    }

    [Fact]
    public void 決めると保存され閉じても戻らない()
    {
        var field = _appearance.EditorThemeField;
        field.IsOpen = true;
        var nord = field.Choices.Single(c => c.Key == "Nord");
        field.Commit(nord);

        Assert.False(field.IsOpen);
        Assert.Same(nord, field.Selected);
        Assert.Equal("Nord", Saved().Appearance.EditorTheme);
    }

    [Fact]
    public void クリックでは切り替わって開いたまま_やめると最後に選んだものへ戻る()
    {
        var field = _appearance.EditorThemeField;
        field.IsOpen = true;
        field.Choose(field.Choices.Single(c => c.Key == "Nord"));
        Assert.True(field.IsOpen);
        var monokai = field.Choices.Single(c => c.Key == "Monokai");
        field.Choose(monokai);
        Assert.True(field.IsOpen);
        Assert.Same(monokai, field.Highlighted);
        Assert.Equal("Monokai", Saved().Appearance.EditorTheme);

        field.Move(1);   // 矢印で試す
        Assert.NotSame(monokai, field.Selected);
        field.IsOpen = false;
        Assert.Same(monokai, field.Selected);
        Assert.Equal("Monokai", Saved().Appearance.EditorTheme);
    }

    [Fact]
    public void 何も試さずに閉じると設定を書かない()
    {
        var field = _appearance.EditorThemeField;
        field.IsOpen = true;
        field.IsOpen = false;
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void 名前と明暗で絞り込める()
    {
        var field = _appearance.EditorThemeField;
        field.IsOpen = true;

        field.Filter = "nord";
        Assert.Contains("Nord", field.Highlighted!.Name);
        field.Filter = "そんなテーマは無い";
        Assert.Empty(field.Choices);
        Assert.Null(field.Highlighted);
        field.Commit(field.Highlighted);
        Assert.True(field.IsOpen);

        field.Filter = "";
        field.Tone = ThemeTone.Light;
        Assert.NotEmpty(field.Choices);
        Assert.All(field.Choices, c => Assert.True(c.IsLight));
    }

    [Fact]
    public void 矢印は端で止まる()
    {
        var field = _appearance.EditorThemeField;
        field.IsOpen = true;
        field.Highlighted = field.Choices[0];
        field.Move(-1);
        Assert.Same(field.Choices[0], field.Highlighted);
        field.Move(3);
        Assert.Same(field.Choices[3], field.Highlighted);
    }

    private ThemeFieldViewModel FieldOf(CustomThemeKind kind) => kind switch
    {
        CustomThemeKind.Editor => _appearance.EditorThemeField,
        CustomThemeKind.Terminal => _appearance.TerminalThemeField,
        _ => _appearance.PreviewThemeField,
    };

    private static string? KeyOf(LoomoSettings s, CustomThemeKind kind) => kind switch
    {
        CustomThemeKind.Editor => s.Appearance.EditorTheme,
        CustomThemeKind.Terminal => s.Appearance.TerminalTheme,
        _ => s.Appearance.MarkdownPreviewTheme,
    };
}
