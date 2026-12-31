using System.ComponentModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.Services.Formatting;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>設定パネル（エディタ等）の ViewModel。
/// 編集内容は共有の <see cref="LoomoSettings"/>（Singleton）へ書き戻し、変更のたびにファイルへ永続化する。</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly LoomoSettings _settings;
    private readonly SettingsStore _store;
    // 初期ロード中の代入で自動保存が走らないようにするためのガード。
    private bool _suppressPersist = true;

    public event Action? Saved;

    [ObservableProperty] private bool _vimEnabled;
    [ObservableProperty] private bool _highlightWhitespace;
    [ObservableProperty] private bool _showLineNumbers;
    [ObservableProperty] private bool _relativeLineNumbers;
    [ObservableProperty] private bool _highlightCurrentLine;
    [ObservableProperty] private bool _wordWrap;
    [ObservableProperty] private bool _showMinimap;
    [ObservableProperty] private bool _showIndentGuides;
    [ObservableProperty] private bool _collapseUsingsOnOpen;

    /// <summary>全言語の保存時整形（整形カテゴリ）。</summary>
    [ObservableProperty] private bool _formatOnSave;

    /// <summary>保存時整形から外す拡張子（空白区切りの入力）。</summary>
    [ObservableProperty] private string _formatOnSaveExcludedExtensions = "";

    /// <summary>保存時に .editorconfig の空白規則を適用するか（整形カテゴリ）。</summary>
    [ObservableProperty] private bool _applyEditorConfigOnSave;
    [ObservableProperty] private bool _autoClosePairs;
    [ObservableProperty] private bool _linkedEditing;
    [ObservableProperty] private bool _showInlayHints;
    [ObservableProperty] private bool _showCaretLineBlame;
    /// <summary>裏で git fetch する（§24.92）。</summary>
    [ObservableProperty] private bool _gitAutoFetch = true;
    [ObservableProperty] private bool _selfUpdateFromSource = true;
    /// <summary>取り消しの履歴を残す（§24.96）。</summary>
    [ObservableProperty] private bool _persistUndoHistory = true;
    [ObservableProperty] private int _tabWidth;
    [ObservableProperty] private bool _useSpacesForTab;
    [ObservableProperty] private string _imagePasteDirectory = "";
    [ObservableProperty] private string _imagePasteFileName = "";
    [ObservableProperty] private string _imagePasteAltText = "";
    [ObservableProperty] private string _status = "";

    /// <summary>入力の先読み（エディタ内蔵の予測）を使うか。</summary>
    [ObservableProperty] private bool _inlineSuggest = true;
    [ObservableProperty] private bool _stickyLines = true;
    [ObservableProperty] private bool _showBreadcrumb = true;
    [ObservableProperty] private bool _yankHighlight = true;
    [ObservableProperty] private bool _rainbowBrackets = true;
    [ObservableProperty] private bool _smoothScrolling = true;

    /// <summary>この画面の欄と、書き戻す先の設定。同じ名前の項目を <see cref="EditorSettings"/>、無ければ
    /// <see cref="LoomoSettings"/> から探すので、欄を足すときは上に 1 行足すだけでよい。</summary>
    internal static readonly IReadOnlyDictionary<string, (PropertyInfo Field, PropertyInfo Setting)> Fields =
        typeof(SettingsViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(field => field.CanWrite && field.Name is not nameof(Status))
            .Select(field => (Field: field, Setting: field.Name is nameof(VimEnabled)
                ? typeof(VimSettings).GetProperty(nameof(VimSettings.Enabled))
                : typeof(EditorSettings).GetProperty(field.Name) ?? typeof(LoomoSettings).GetProperty(field.Name)))
            .Where(pair => pair.Setting is not null)
            .ToDictionary(pair => pair.Field.Name, pair => (pair.Field, pair.Setting!));

    public SettingsViewModel(LoomoSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        LoadFields();
    }

    /// <summary>設定が外（別のプロセスの設定画面）で変わった：欄へ写して、開いているエディタへ当てさせる。</summary>
    public void TakeInOutsideChange()
    {
        LoadFields();
        Saved?.Invoke();
    }

    private void LoadFields()
    {
        _suppressPersist = true;
        foreach (var (field, setting) in Fields.Values)
        {
            var value = setting.GetValue(OwnerOf(setting));
            field.SetValue(this, value is List<string> extensions ? FormatOnSavePolicy.FormatExtensions(extensions) : value);
        }
        _suppressPersist = false;
    }

    private object OwnerOf(PropertyInfo setting)
        => setting.DeclaringType == typeof(EditorSettings) ? _settings.Editor
            : setting.DeclaringType == typeof(VimSettings) ? _settings.Vim : _settings;

    /// <summary>欄が変わったら、その場で共有の設定へ書き戻してファイルへ保存する（「保存」ボタンは無い）。</summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_suppressPersist || e.PropertyName is not { } name || !Fields.TryGetValue(name, out var pair)) return;

        var value = pair.Field.GetValue(this);
        pair.Setting.SetValue(OwnerOf(pair.Setting), value switch
        {
            string text when pair.Setting.PropertyType == typeof(List<string>) => FormatOnSavePolicy.ParseExtensions(text),
            string text => text.Trim(),
            int and <= 0 => new EditorSettings().TabWidth,
            _ => value,
        });
        try
        {
            _store.Save(_settings);
            Status = "設定を反映しました（自動保存済み）";
        }
        catch (Exception ex)
        {
            Status = $"保存に失敗しました: {ex.Message}";
            return;
        }
        Saved?.Invoke();
    }
}
