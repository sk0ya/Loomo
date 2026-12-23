using System;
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
/// 軽く色を試せるよう、当てるのと保存するのを分ける：パレットで行を動かす・設定の一覧を矢印で送る間は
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

    private enum SaveMode { None, Deferred, Now }

    /// <summary>設定の一覧から選んだ（クリック・矢印）：当てて、少し待ってから保存する（矢印で送り続ける間は書かない）。</summary>
    private void SelectSetFromList(PresetSwatch app) => SelectSet(app, SaveMode.Deferred);

    private void SelectSet(PresetSwatch app, SaveMode save)
    {
        var editor = Same(EditorThemes, app.Key) ?? SelectedEditorTheme;
        var terminal = Same(TerminalThemes, app.Key) ?? SelectedTerminalTheme;
        var preview = Same(PreviewThemes, app.Key) ?? Same(PreviewThemes, MarkdownPage.NormalizeStyle(app.Key)) ?? SelectedPreviewTheme;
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

        switch (save)
        {
            case SaveMode.Now:
                _saveTimer?.Stop();
                Persist($"テーマを「{app.Name}」にしました");
                break;
            case SaveMode.Deferred:
                _saveTimer ??= NewSaveTimer();
                _saveTimer.Stop();
                _saveTimer.Start();
                Status = $"テーマを「{app.Name}」にしました";
                break;
        }
    }

    private DispatcherTimer NewSaveTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Persist($"テーマを「{SelectedTheme.Name}」にしました");
        };
        return timer;
    }

    /// <summary>同梱テーマの中から同じ名前の欄を探す（自分のテーマ ★ は名前が揃わないので連動させない）。</summary>
    private static PresetSwatch? Same(System.Collections.Generic.IReadOnlyList<PresetSwatch> choices, string? key) =>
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
            _themeManager.ApplyUserTheme(user);
        else if (Enum.TryParse<AppTheme>(app.Key, out var theme))
            _themeManager.ApplyTheme(theme);
        AppearanceChanged?.Invoke();
    }
}
