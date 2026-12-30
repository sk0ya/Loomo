using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>テーマの一覧の明暗の絞り込み。</summary>
public enum ThemeTone { All, Dark, Light }

/// <summary>設定「外観」のテーマ欄 1 つ（アプリ全体・エディタ・ターミナル・Markdown プレビュー、2026-12-30）。ふだんは
/// いまのテーマの 1 行だけで、押すと見本のタイルが開く。クリックで切り替わり、続けて見比べられるよう開いたまま。
/// 矢印で動かす間は試着で、決めずに閉じると最後に選んだテーマ（無ければ開く前）へ戻る。
/// 設定画面は部屋と別のプロセスで、部屋は設定ファイルを見て塗り替えるので、試着も少し待って保存する。</summary>
public sealed partial class ThemeFieldViewModel : ObservableObject
{
    private AppearanceViewModel.ThemeSetSnapshot? _before;
    private bool _tried;
    private bool _syncing;

    public ThemeFieldViewModel(AppearanceViewModel appearance, CustomThemeKind kind, string title, string createToolTip)
    {
        (Appearance, Kind, Title, CreateToolTip) = (appearance, kind, title, createToolTip);
        appearance.PropertyChanged += OnAppearanceChanged;
    }

    public AppearanceViewModel Appearance { get; }
    public CustomThemeKind Kind { get; }
    public string Title { get; }
    public string CreateToolTip { get; }

    /// <summary>いまのテーマ（閉じているときの 1 行）。</summary>
    public AppearanceViewModel.PresetSwatch Selected => Appearance.SelectedThemeOf(Kind);

    /// <summary>絞り込んだあとのタイル。</summary>
    [ObservableProperty] private IReadOnlyList<AppearanceViewModel.PresetSwatch> _choices = [];
    [ObservableProperty] private AppearanceViewModel.PresetSwatch? _highlighted;
    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private ThemeTone _tone;
    [ObservableProperty] private bool _isOpen;

    /// <summary>クリック：そのテーマにする。次々に押して見比べられるよう、閉じない。</summary>
    public void Choose(AppearanceViewModel.PresetSwatch choice)
    {
        if (!IsOpen) return;
        if (_tried || !ReferenceEquals(choice, Selected))
            Appearance.CommitTheme(Kind, choice);
        _before = Appearance.CaptureThemeSet();   // このあと矢印で試してやめたら、ここへ戻る
        _tried = false;
        Highlighted = choice;
    }

    /// <summary>Enter：決めて閉じる。</summary>
    public void Commit(AppearanceViewModel.PresetSwatch? choice)
    {
        if (!IsOpen || choice is null) return;
        Choose(choice);
        IsOpen = false;
    }

    /// <summary>矢印：タイルを <paramref name="step"/> 枚ぶん動かす（端では止まる）。</summary>
    public void Move(int step)
    {
        if (Choices.Count == 0) return;
        var at = Highlighted is { } now ? Choices.ToList().IndexOf(now) : -1;
        var next = at < 0 ? 0 : at + step;
        if (next >= 0 && next < Choices.Count)
            Highlighted = Choices[next];
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            _before = Appearance.CaptureThemeSet();
            _tried = false;
            _syncing = true;
            Filter = "";
            Tone = ThemeTone.All;
            _syncing = false;
            Compose(Selected);
            return;
        }
        // 決めずに閉じた（Esc・外を押した）：試していたら、最後に選んだテーマ（無ければ開く前）へ戻す。
        if (_before is { } before && _tried)
            Appearance.CancelTheme(Kind, before);
        _before = null;
    }

    partial void OnHighlightedChanged(AppearanceViewModel.PresetSwatch? value)
    {
        if (_syncing || !IsOpen || value is null || ReferenceEquals(value, Selected)) return;
        _tried = true;
        Appearance.TryTheme(Kind, value);
    }

    partial void OnFilterChanged(string value)
    {
        if (_syncing) return;
        Compose(Highlighted);
        // 打って絞ったら、そのまま Enter で決められるよう先頭を選ぶ。
        if (Highlighted is null && value.Trim().Length > 0 && Choices.Count > 0)
            Highlighted = Choices[0];
    }

    partial void OnToneChanged(ThemeTone value)
    {
        if (!_syncing) Compose(Highlighted);
    }

    /// <summary>タイルを並べ直す。<paramref name="keep"/> が残っていれば選んだままにする（ここでは試着しない）。</summary>
    private void Compose(AppearanceViewModel.PresetSwatch? keep)
    {
        _syncing = true;
        try
        {
            var words = Filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            Choices = Appearance.ThemesOf(Kind).Where(c =>
                (Tone == ThemeTone.All || c.IsLight == (Tone == ThemeTone.Light))
                && words.All(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
                                  || c.Key.Contains(w, StringComparison.OrdinalIgnoreCase))).ToArray();
            Highlighted = Choices.FirstOrDefault(c => ReferenceEquals(c, keep));
        }
        finally { _syncing = false; }
    }

    private void OnAppearanceChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 名前が空＝設定を外から取り込んだ（全部変わった）。
        var all = string.IsNullOrEmpty(e.PropertyName);
        if (all || e.PropertyName == AppearanceViewModel.SelectedThemeNameOf(Kind))
            OnPropertyChanged(nameof(Selected));
        if (IsOpen && e.PropertyName == AppearanceViewModel.ThemesNameOf(Kind))
            Compose(Highlighted);   // 開いている間に自分のテーマが増えた・消えた
    }
}
