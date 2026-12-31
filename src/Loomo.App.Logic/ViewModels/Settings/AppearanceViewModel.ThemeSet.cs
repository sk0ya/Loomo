using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Models;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>カラーテーマを「部屋ひとそろい」で当てる（2026-12-23）。アプリの画面のテーマを 1 つ選ぶと、同じ名前の
/// エディタ・ターミナル・Markdown プレビューのテーマも一緒に変える（無ければその欄はそのまま）。個別の欄は下段に残り、
/// あとから別々に選び直せる。
///
/// 軽く色を試せるよう、当てるのと保存するのを分ける：パレットで行を動かす間は
/// <see cref="TryThemeSet"/>（保存しない）、決めたら <see cref="CommitThemeSet"/>、取り消しは
/// <see cref="RestoreThemeSet"/>。矢印を押し続けても重くならないよう、実際の塗り替えは最後の 1 回にまとめる。</summary>
public sealed partial class AppearanceViewModel
{
    /// <summary>テーマを当てる前の 4 欄（パレットで試して Esc したときに戻す先）。</summary>
    public sealed record ThemeSetSnapshot(PresetSwatch App, PresetSwatch Editor, PresetSwatch Terminal, PresetSwatch Preview);

    /// <summary>コードから選択を動かしている間は、各欄の変更通知（OnSelectedXxxChanged）で二重に当て・保存しない。</summary>
    private bool _applyingSet;
    private PresetSwatch? _pendingApp;
    private bool _applyScheduled;
    private DispatcherTimer? _saveTimer;
    private string _saveMessage = "";

    public ThemeSetSnapshot CaptureThemeSet() =>
        new(SelectedTheme, SelectedEditorTheme, SelectedTerminalTheme, SelectedPreviewTheme);

    /// <summary>試しに当てる（保存しない）。</summary>
    public void TryThemeSet(PresetSwatch app) => SelectSet(app, save: SaveMode.None);

    /// <summary>決める：当てて保存する。</summary>
    public void CommitThemeSet(PresetSwatch app) => SelectSet(app, save: SaveMode.Now);

    /// <summary>試す前へ戻す（保存は試している間にしていないので、戻すだけ）。</summary>
    public void RestoreThemeSet(ThemeSetSnapshot s)
    {
        _saveTimer?.Stop();
        _applyingSet = true;
        try
        {
            SelectedTheme = s.App;
            SelectedEditorTheme = s.Editor;
            SelectedTerminalTheme = s.Terminal;
            SelectedPreviewTheme = s.Preview;
        }
        finally { _applyingSet = false; }
        WriteSet(s.App, s.Editor.Key, s.Terminal.Key, s.Preview.Key);
        ScheduleApply(s.App);
    }

    // ===== 設定の 4 つのテーマ欄（ThemeFieldViewModel）=====
    // 設定画面は部屋と別のプロセスで、部屋へは設定ファイルを通して届く。試している間も少し待って保存し、やめたら戻して保存する。

    public ThemeFieldViewModel AppThemeField { get; }
    public ThemeFieldViewModel EditorThemeField { get; }
    public ThemeFieldViewModel TerminalThemeField { get; }
    public ThemeFieldViewModel PreviewThemeField { get; }

    internal IReadOnlyList<PresetSwatch> ThemesOf(CustomThemeKind kind) => kind switch
    {
        CustomThemeKind.App => Themes,
        CustomThemeKind.Editor => EditorThemes,
        CustomThemeKind.Terminal => TerminalThemes,
        _ => PreviewThemes,
    };

    internal PresetSwatch SelectedThemeOf(CustomThemeKind kind) => Pick(CaptureThemeSet(), kind);

    internal static string ThemesNameOf(CustomThemeKind kind) => kind switch
    {
        CustomThemeKind.App => nameof(Themes),
        CustomThemeKind.Editor => nameof(EditorThemes),
        CustomThemeKind.Terminal => nameof(TerminalThemes),
        _ => nameof(PreviewThemes),
    };

    internal static string SelectedThemeNameOf(CustomThemeKind kind) => kind switch
    {
        CustomThemeKind.App => nameof(SelectedTheme),
        CustomThemeKind.Editor => nameof(SelectedEditorTheme),
        CustomThemeKind.Terminal => nameof(SelectedTerminalTheme),
        _ => nameof(SelectedPreviewTheme),
    };

    private static PresetSwatch Pick(ThemeSetSnapshot set, CustomThemeKind kind) => kind switch
    {
        CustomThemeKind.App => set.App,
        CustomThemeKind.Editor => set.Editor,
        CustomThemeKind.Terminal => set.Terminal,
        _ => set.Preview,
    };

    /// <summary>設定の欄で試す（少し待って保存＝部屋にも見える）。</summary>
    internal void TryTheme(CustomThemeKind kind, PresetSwatch choice) => SelectTheme(kind, choice, SaveMode.Deferred);

    /// <summary>設定の欄で決める。</summary>
    internal void CommitTheme(CustomThemeKind kind, PresetSwatch choice) => SelectTheme(kind, choice, SaveMode.Now);

    /// <summary>設定の欄で試すのをやめた：開く前へ戻して保存する。</summary>
    internal void CancelTheme(CustomThemeKind kind, ThemeSetSnapshot before)
    {
        if (kind == CustomThemeKind.App)
        {
            RestoreThemeSet(before);
            Persist("元のテーマに戻しました");
        }
        else
            SelectTheme(kind, Pick(before, kind), SaveMode.Now);
    }

    private void SelectTheme(CustomThemeKind kind, PresetSwatch choice, SaveMode save)
    {
        if (kind == CustomThemeKind.App)
        {
            SelectSet(choice, save);
            return;
        }
        _applyingSet = true;
        try
        {
            switch (kind)
            {
                case CustomThemeKind.Editor:
                    SelectedEditorTheme = choice;
                    _settings.Appearance.EditorTheme = choice.Key;
                    break;
                case CustomThemeKind.Terminal:
                    SelectedTerminalTheme = choice;
                    _settings.Appearance.TerminalTheme = choice.Key;
                    break;
                default:
                    SelectedPreviewTheme = choice;
                    _settings.Appearance.MarkdownPreviewTheme = choice.Key;
                    break;
            }
        }
        finally { _applyingSet = false; }
        AppearanceChanged?.Invoke();
        Save(save, $"{ThemeSchemas.For(kind).Title}のテーマを「{choice.Name}」にしました");
    }

    private enum SaveMode { None, Deferred, Now }

    /// <summary>設定の一覧から選んだ（クリック・矢印）：当てて、少し待ってから保存する（矢印で送り続ける間は書かない）。</summary>
    private void SelectSetFromList(PresetSwatch app) => SelectSet(app, SaveMode.Deferred);

    private void SelectSet(PresetSwatch app, SaveMode save)
    {
        var editor = Same(EditorThemes, app.Key) ?? SelectedEditorTheme;
        var terminal = Same(TerminalThemes, app.Key) ?? SelectedTerminalTheme;
        var preview = Same(PreviewThemes, UserThemes.IsUserKey(app.Key) ? null : MarkdownPage.PreviewTheme(app.Key).Key) ?? SelectedPreviewTheme;
        _applyingSet = true;
        try
        {
            SelectedTheme = app;
            SelectedEditorTheme = editor;
            SelectedTerminalTheme = terminal;
            SelectedPreviewTheme = preview;
        }
        finally { _applyingSet = false; }
        WriteSet(app, editor.Key, terminal.Key, preview.Key);
        ScheduleApply(app);

        Save(save, $"テーマを「{app.Name}」にしました");
    }

    private void Save(SaveMode save, string message)
    {
        switch (save)
        {
            case SaveMode.Now:
                _saveTimer?.Stop();
                Persist(message);
                break;
            case SaveMode.Deferred:
                _saveMessage = message;
                _saveTimer ??= NewSaveTimer();
                _saveTimer.Stop();
                _saveTimer.Start();
                Status = message;
                break;
        }
    }

    /// <summary>矢印を押し続ける間（約 30ms ごと）は書かず、止まったらすぐ部屋に見える長さ。</summary>
    private DispatcherTimer NewSaveTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Persist(_saveMessage);
        };
        return timer;
    }

    /// <summary>同梱テーマの中から同じ名前の欄を探す（自分のテーマ ★ は名前が揃わないので連動させない）。</summary>
    private static PresetSwatch? Same(IReadOnlyList<PresetSwatch> choices, string? key) =>
        UserThemes.IsUserKey(key) ? null
            : choices.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>設定（メモリ上）へ書く。ファイルへの保存は <see cref="Persist"/> の仕事。</summary>
    private void WriteSet(PresetSwatch app, string editor, string terminal, string preview)
    {
        if (UserThemes.TryGet(CustomThemeKind.App, app.Key) is { } user)
            _settings.UserTheme = user.Id;
        else if (Enum.TryParse<AppTheme>(app.Key, out var theme))
        {
            _settings.UserTheme = null;
            _settings.Theme = theme;
        }
        _settings.Appearance.EditorTheme = editor;
        _settings.Appearance.TerminalTheme = terminal;
        _settings.Appearance.MarkdownPreviewTheme = preview;
    }

    /// <summary>塗り替えは最後に選んだ 1 つだけ（矢印を押し続けたときに途中のテーマを全部塗らない）。
    /// 入力より低い優先度で回すので、キーの反応は塗り替えを待たない。</summary>
    private void ScheduleApply(PresetSwatch app)
    {
        _pendingApp = app;
        if (_applyScheduled) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) { ApplyPending(); return; }
        _applyScheduled = true;
        dispatcher.BeginInvoke(ApplyPending, DispatcherPriority.Background);
    }

    private void ApplyPending()
    {
        _applyScheduled = false;
        if (_pendingApp is not { } app) return;
        _pendingApp = null;
        if (UserThemes.TryGet(CustomThemeKind.App, app.Key) is { } user)
            _themeManager.ApplyTheme(user);
        else if (Enum.TryParse<AppTheme>(app.Key, out var theme))
            _themeManager.ApplyTheme(theme);
        AppearanceChanged?.Invoke();
    }
}
