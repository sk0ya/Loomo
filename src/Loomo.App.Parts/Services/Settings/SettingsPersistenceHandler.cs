using sk0ya.Loomo.Services.Formatting;

namespace sk0ya.Loomo.App.Services;

public sealed record SettingsCommandResult(bool Success, string Message);

public sealed record SettingsFormState
{
    public bool VimEnabled { get; init; }
    public bool HighlightWhitespace { get; init; }
    public bool ShowLineNumbers { get; init; }
    public bool RelativeLineNumbers { get; init; }
    public bool HighlightCurrentLine { get; init; }
    public bool WordWrap { get; init; }
    public bool ShowMinimap { get; init; }
    public bool ShowIndentGuides { get; init; }
    public bool CollapseUsingsOnOpen { get; init; }

    /// <summary>全言語の保存時整形（:Format と同じ経路）。</summary>
    public bool FormatOnSave { get; init; }

    /// <summary>保存時整形から外す拡張子（設定画面の入力そのまま。空白・カンマ区切り）。</summary>
    public string FormatOnSaveExcludedExtensions { get; init; } = "";

    /// <summary>保存時に .editorconfig の空白規則（行末空白・末尾改行・改行コード）を適用するか。</summary>
    public bool ApplyEditorConfigOnSave { get; init; }
    public bool AutoClosePairs { get; init; }
    public bool LinkedEditing { get; init; }
    public bool ShowInlayHints { get; init; }
    public bool ShowCaretLineBlame { get; init; }
    public bool GitAutoFetch { get; init; }
    public bool SelfUpdateFromSource { get; init; }
    public bool PersistUndoHistory { get; init; }

    /// <summary>入力の先読み（エディタ内蔵の予測）を使うか。</summary>
    public bool InlineSuggest { get; init; }
    public bool StickyLines { get; init; }
    public bool ShowBreadcrumb { get; init; }
    public bool YankHighlight { get; init; }
    public bool RainbowBrackets { get; init; }
    public bool SmoothScrolling { get; init; }
    public int TabWidth { get; init; }
    public bool UseSpacesForTab { get; init; }
    public string ImagePasteDirectory { get; init; } = "";
    public string ImagePasteFileName { get; init; } = "";
    public string ImagePasteAltText { get; init; } = "";
}

/// <summary>設定フォームと永続化モデルの相互変換および保存を担当する。</summary>
public sealed class SettingsPersistenceHandler
{
    private readonly LoomoSettings _settings;
    private readonly SettingsStore _store;

    public SettingsPersistenceHandler(LoomoSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
    }

    public SettingsFormState Load() => new()
    {
        VimEnabled = _settings.Vim.Enabled,
        HighlightWhitespace = _settings.Editor.HighlightWhitespace,
        ShowLineNumbers = _settings.Editor.ShowLineNumbers,
        RelativeLineNumbers = _settings.Editor.RelativeLineNumbers,
        HighlightCurrentLine = _settings.Editor.HighlightCurrentLine,
        WordWrap = _settings.Editor.WordWrap,
        ShowMinimap = _settings.Editor.ShowMinimap,
        ShowIndentGuides = _settings.Editor.ShowIndentGuides,
        CollapseUsingsOnOpen = _settings.Editor.CollapseUsingsOnOpen,
        FormatOnSave = _settings.Editor.FormatOnSave,
        FormatOnSaveExcludedExtensions = FormatOnSavePolicy.FormatExtensions(
            _settings.Editor.FormatOnSaveExcludedExtensions),
        ApplyEditorConfigOnSave = _settings.Editor.ApplyEditorConfigOnSave,
        AutoClosePairs = _settings.Editor.AutoClosePairs,
        LinkedEditing = _settings.Editor.LinkedEditing,
        ShowInlayHints = _settings.Editor.ShowInlayHints,
        ShowCaretLineBlame = _settings.Editor.ShowCaretLineBlame,
        GitAutoFetch = _settings.GitAutoFetch,
        SelfUpdateFromSource = _settings.SelfUpdateFromSource,
        PersistUndoHistory = _settings.Editor.PersistUndoHistory,
        InlineSuggest = _settings.Editor.InlineSuggest,
        StickyLines = _settings.Editor.StickyLines,
        ShowBreadcrumb = _settings.Editor.ShowBreadcrumb,
        YankHighlight = _settings.Editor.YankHighlight,
        RainbowBrackets = _settings.Editor.RainbowBrackets,
        SmoothScrolling = _settings.Editor.SmoothScrolling,
        TabWidth = _settings.Editor.TabWidth,
        UseSpacesForTab = _settings.Editor.UseSpacesForTab,
        ImagePasteDirectory = _settings.Editor.ImagePasteDirectory,
        ImagePasteFileName = _settings.Editor.ImagePasteFileName,
        ImagePasteAltText = _settings.Editor.ImagePasteAltText,
    };

    public SettingsCommandResult Save(SettingsFormState form)
    {
        _settings.Vim.Enabled = form.VimEnabled;
        _settings.Editor.HighlightWhitespace = form.HighlightWhitespace;
        _settings.Editor.ShowLineNumbers = form.ShowLineNumbers;
        _settings.Editor.RelativeLineNumbers = form.RelativeLineNumbers;
        _settings.Editor.HighlightCurrentLine = form.HighlightCurrentLine;
        _settings.Editor.WordWrap = form.WordWrap;
        _settings.Editor.ShowMinimap = form.ShowMinimap;
        _settings.Editor.ShowIndentGuides = form.ShowIndentGuides;
        _settings.Editor.CollapseUsingsOnOpen = form.CollapseUsingsOnOpen;
        _settings.Editor.FormatOnSave = form.FormatOnSave;
        _settings.Editor.FormatOnSaveExcludedExtensions =
            FormatOnSavePolicy.ParseExtensions(form.FormatOnSaveExcludedExtensions);
        _settings.Editor.ApplyEditorConfigOnSave = form.ApplyEditorConfigOnSave;
        _settings.Editor.AutoClosePairs = form.AutoClosePairs;
        _settings.Editor.LinkedEditing = form.LinkedEditing;
        _settings.Editor.ShowInlayHints = form.ShowInlayHints;
        _settings.Editor.ShowCaretLineBlame = form.ShowCaretLineBlame;
        _settings.GitAutoFetch = form.GitAutoFetch;
        _settings.SelfUpdateFromSource = form.SelfUpdateFromSource;
        _settings.Editor.PersistUndoHistory = form.PersistUndoHistory;
        _settings.Editor.InlineSuggest = form.InlineSuggest;
        _settings.Editor.StickyLines = form.StickyLines;
        _settings.Editor.ShowBreadcrumb = form.ShowBreadcrumb;
        _settings.Editor.YankHighlight = form.YankHighlight;
        _settings.Editor.RainbowBrackets = form.RainbowBrackets;
        _settings.Editor.SmoothScrolling = form.SmoothScrolling;
        _settings.Editor.TabWidth = form.TabWidth > 0 ? form.TabWidth : 2;
        _settings.Editor.UseSpacesForTab = form.UseSpacesForTab;
        _settings.Editor.ImagePasteDirectory = form.ImagePasteDirectory.Trim();
        _settings.Editor.ImagePasteFileName = form.ImagePasteFileName.Trim();
        _settings.Editor.ImagePasteAltText = form.ImagePasteAltText.Trim();
        try
        {
            _store.Save(_settings);
            return new SettingsCommandResult(true, "設定を反映しました（自動保存済み）");
        }
        catch (Exception ex)
        {
            return new SettingsCommandResult(false, $"保存に失敗しました: {ex.Message}");
        }
    }
}
