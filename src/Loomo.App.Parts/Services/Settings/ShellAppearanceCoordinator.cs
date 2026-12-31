using sk0ya.Loomo.Services.Languages;

namespace sk0ya.Loomo.App.Services;

/// <summary>エディタとターミナルへの設定・テーマ適用を一元管理する。</summary>
public sealed class ShellAppearanceCoordinator
{
    private readonly LoomoSettings _settings;
    private readonly Func<Color> _accentColor;

    public ShellAppearanceCoordinator(LoomoSettings settings, Func<Color> accentColor)
    {
        _settings = settings;
        _accentColor = accentColor;
    }

    public void ApplyEditorOptions(VimEditorControl control)
    {
        var settings = _settings.Editor;
        control.Engine.Options.HighlightWhitespace = settings.HighlightWhitespace;
        control.InvalidateVisual();
        SetOption(control, "number", settings.ShowLineNumbers);
        SetOption(control, "relativenumber", settings.RelativeLineNumbers);
        SetOption(control, "cursorline", settings.HighlightCurrentLine);
        SetOption(control, "wrap", settings.WordWrap);
        SetOption(control, "minimap", settings.ShowMinimap);
        SetOption(control, "indentguides", settings.ShowIndentGuides);
        SetOption(control, "pairs", settings.AutoClosePairs);
        // 連動編集（タグ名の開き/閉じを同時に書き換える）。未対応の Editor では set が黙って無視される。
        SetOption(control, "linkedediting", settings.LinkedEditing);
        SetOption(control, "inlayhints", settings.ShowInlayHints);
        control.ShowCaretLineBlame = settings.ShowCaretLineBlame;
        SetOption(control, "inlinesuggest", settings.InlineSuggest);
        SetOption(control, "stickylines", settings.StickyLines);
        SetOption(control, "breadcrumb", settings.ShowBreadcrumb);
        SetOption(control, "yankhighlight", settings.YankHighlight);
        SetOption(control, "rainbowbrackets", settings.RainbowBrackets);
        SetOption(control, "scrollanimation", settings.SmoothScrolling);
        control.SetTabWidth(settings.TabWidth, settings.UseSpacesForTab);
        control.ImagePasteOptions = new Editor.Core.Editing.ImagePasteOptions
        {
            Directory = settings.ImagePasteDirectory,
            FileName = settings.ImagePasteFileName,
            AltText = settings.ImagePasteAltText
        };
    }

    /// <summary>C# ファイルを読み込んだ<b>その場で</b> using 節を閉じる。
    ///
    /// <para>以前は LSP の foldingRange が <c>FoldManager</c> へ現れるのを 100ms 間隔・最大10秒
    /// 待っていた。待てば当然、本文が読めるようになった後で畳まれて文字が動く——しかも実測で
    /// Roslyn は using 節を範囲として返さないことがあり、その 10 秒は空振りに終わる。
    /// using の固まりは文字を見れば分かるので、サーバーを待たずにここで閉じる。
    /// 呼び出し元は <c>LoadFile</c> の直後（同じ UI スレッドの同じ間）なので、
    /// <b>最初の描画からもう閉じている</b>。</para></summary>
    public void ApplyUsingFoldingOnOpen(VimEditorControl control)
    {
        if (!_settings.Editor.CollapseUsingsOnOpen
            || !string.Equals(Path.GetExtension(control.FilePath), ".cs", StringComparison.OrdinalIgnoreCase))
            return;

        var usingRanges = CSharpUsingFoldMatcher.Find(control.Text);
        if (usingRanges.Count == 0) return;

        CloseUsingRanges(control.Engine.CurrentBuffer.Folds, usingRanges);

        // FoldManager は Core の状態なので、既存の OptionsChanged 経路で Canvas へ再描画を通知する。
        control.ExecuteCommand($"set {(control.Engine.Options.Number ? "" : "no")}number");
    }

    internal static void CloseUsingRanges(
        Editor.Core.Folds.FoldManager folds,
        IReadOnlyList<Editor.Core.Lsp.LspFoldingRange> usingRanges)
    {
        foreach (var range in usingRanges)
        {
            // 範囲がまだ無ければ作る（作った時点で閉じている・以後サーバーの範囲では消えない）。
            folds.CreateFold(range.StartLine, range.EndLine);
            // ただし CreateFold は既存の範囲と重なると何もしない。namespace X { using …; } のように
            // using が他の範囲の内側に居ると作られず、そのまま CloseFold(先頭行) を呼べば閉じるのは
            // その行の最内フォールド＝namespace そのもの——頼んでいないのにファイルが丸ごと畳まれる。
            // 読み込み直後は Folds が空なので出ないが、設定の再適用（ApplyEditorSettingsToOpenEditorTabs）は
            // foldingRange が届いたあとの既存タブに掛かる。閉じるのは、その行の最内フォールドが
            // using の固まりそのものだったときだけ。畳めないなら畳まない＝他人の範囲には触らない。
            if (folds.FindFoldAt(range.StartLine) is { } fold
                && fold.StartLine == range.StartLine && fold.EndLine == range.EndLine
                && !fold.IsClosed)
                folds.CloseFold(range.StartLine);
        }
    }

    public void ApplyEditorAppearance(VimEditorControl control)
    {
        control.SetTheme(BuildEditorTheme());
        var appearance = _settings.Appearance;
        if (!string.IsNullOrWhiteSpace(appearance.EditorFontFamily))
            control.EditorFontFamily = appearance.EditorFontFamily;
        if (appearance.EditorFontSize > 0)
            control.EditorFontSize = appearance.EditorFontSize;
    }

    public void ApplyTerminalAppearance(TerminalTabView view)
    {
        var appearance = _settings.Appearance;
        view.SetColorTheme(BuildTerminalColorTheme(appearance.TerminalTheme));
        var family = string.IsNullOrWhiteSpace(appearance.TerminalFontFamily)
            ? view.FontFamilyName : appearance.TerminalFontFamily;
        var size = appearance.TerminalFontSize > 0 ? appearance.TerminalFontSize : view.TerminalFontSize;
        view.SetFont(family, size);
        view.SetFontLigaturesEnabled(appearance.TerminalFontLigatures);
        view.ShowLineTimeOnHover = appearance.TerminalLineTimeOnHover;
    }

    internal EditorTheme BuildEditorTheme()
    {
        var accent = _accentColor();
        var selection = new SolidColorBrush(Color.FromArgb(0x99, accent.R, accent.G, accent.B));
        var baseTheme = ResolveEditorTheme(_settings.Appearance.EditorTheme);
        var clone = new EditorTheme();
        foreach (var property in typeof(EditorTheme).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || !property.CanWrite)
                continue;
            property.SetValue(clone,
                property.Name == nameof(EditorTheme.SelectionBg) ? selection : property.GetValue(baseTheme));
        }
        return clone;
    }

    /// <summary>保存名から配色を解決する。エディタのライブラリが持つ配色はそれを、ほかはテーマの色から作る。無ければ既定の Dracula。</summary>
    internal static EditorTheme ResolveEditorTheme(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "dark" => EditorTheme.Dark, "nord" => EditorTheme.Nord,
        "tokyonight" => EditorTheme.TokyoNight, "onedark" => EditorTheme.OneDark, "dracula" => EditorTheme.Dracula,
        var other => UserThemes.Find(CustomThemeKind.Editor, other) is { } theme ? EditorThemePresets.FromCustom(theme) : EditorTheme.Dracula,
    };

    private static void SetOption(VimEditorControl control, string name, bool value)
        => control.ExecuteCommand($"set {(value ? "" : "no")}{name}");

    internal static TerminalColorTheme BuildTerminalColorTheme(string? name) => TerminalThemes.GetValue(
        UserThemes.Find(CustomThemeKind.Terminal, name) ?? BuiltInThemes.Find(CustomThemeKind.Terminal, nameof(AppTheme.Dark))!,
        // ANSI の 16 色は欄の並び（黒・赤・緑・黄・青・紫・水色・白 → 明るい版）どおり。
        t => new TerminalColorTheme(t["foreground"], t["background"], ThemeSchemas.AnsiKeys.Select(k => t[k]).ToArray(), t["cursor"],
            Color.FromArgb(t.IsLight ? (byte)0xFF : (byte)0xDD, t["selection"].R, t["selection"].G, t["selection"].B)));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CustomTheme, TerminalColorTheme> TerminalThemes = new();
}
