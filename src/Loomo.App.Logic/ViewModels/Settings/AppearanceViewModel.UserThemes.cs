using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>自分のテーマ（<see cref="UserThemes"/>）を外観パネルの 4 つの選択欄へ並べる部分。テーマは種類ごと
/// （アプリの画面・エディタ・ターミナル・Markdown プレビュー）に別々に作り、作った種類の欄にだけ「★ 名前」で並ぶ。
/// themes フォルダーへ保存し直すたびに並べ直して当て直す。</summary>
public sealed partial class AppearanceViewModel
{
    /// <summary>ファイルをエディタで開いてほしいとき（編集画面の「JSON を開く」）。</summary>
    public event Action<string>? OpenFileRequested;

    /// <summary>読めなかったテーマファイルと理由（無ければ空）。</summary>
    [ObservableProperty] private string _userThemeErrors = "";

    public string UserThemesFolder => UserThemes.Folder;

    /// <summary>テーマの色見本（背景・アクセント相当・文字）。自分のテーマには ★ を付ける。</summary>
    internal static PresetSwatch Chip(CustomTheme t) => new(t.Key, t.BuiltIn ? t.Name : $"★ {t.Name}",
        t.Hex("background"), CustomThemeFormat.Hex(SwatchAccent(t)), t.Hex("foreground"));

    private static Color SwatchAccent(CustomTheme t) => t.Kind switch
    {
        CustomThemeKind.App or CustomThemeKind.Editor => t["accent"],
        CustomThemeKind.Terminal => t["blue"],
        _ => t["link"],
    };

    /// <summary>同梱のテーマ＋その種類の自分のテーマで 4 つの一覧を組み直す（<see cref="PresetSwatch"/> は値で比べるので、
    /// 選択中のテーマはコンボボックスの選択が外れない）。</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(Themes), nameof(EditorThemes), nameof(TerminalThemes), nameof(PreviewThemes))]
    private void ComposeChoices()
    {
        static PresetSwatch[] Chips(CustomThemeKind kind) => BuiltInThemes.All(kind).Concat(UserThemes.All(kind)).Select(Chip).ToArray();
        Themes = Chips(CustomThemeKind.App);
        EditorThemes = Chips(CustomThemeKind.Editor);
        TerminalThemes = Chips(CustomThemeKind.Terminal);
        PreviewThemes = Chips(CustomThemeKind.Preview);
        var problems = UserThemes.Errors.Concat(MissingUserThemes()).ToArray();
        UserThemeErrors = problems.Length == 0 ? "" : "読めなかったテーマ：\n" + string.Join("\n", problems);
    }

    /// <summary>欄で選んでいる自分のテーマが見つからないとき（消した・名前を変えた・前の形のまま）、その欄は既定の
    /// 配色（一覧の先頭／アプリ全体は同梱のテーマ）で塗られる。黙って色が変わらないよう理由を並べる。</summary>
    private IEnumerable<string> MissingUserThemes()
    {
        var ap = _settings.Appearance;
        var saved = new (CustomThemeKind Kind, string? Key)[]
        {
            (CustomThemeKind.App, _settings.UserTheme is { } id ? CustomTheme.KeyPrefix + id : null),
            (CustomThemeKind.Editor, ap.EditorTheme),
            (CustomThemeKind.Terminal, ap.TerminalTheme),
            (CustomThemeKind.Preview, ap.MarkdownPreviewTheme),
        };
        foreach (var (kind, key) in saved)
        {
            if (!UserThemes.IsUserKey(key) || UserThemes.TryGet(kind, key) is not null) continue;
            var schema = ThemeSchemas.For(kind);
            var name = key!.Trim()[CustomTheme.KeyPrefix.Length..];
            yield return $"{schema.Title}で選んでいた「{name}」が {schema.Folder}/ に見つかりません（いまは既定の配色です）";
        }
    }

    /// <summary>いまのアプリ全体テーマに当たる選択肢。自分のテーマが消えていたら同梱の <see cref="LoomoSettings.Theme"/>。</summary>
    private PresetSwatch CurrentThemeChoice() =>
        (_settings.UserTheme is { } id
            ? Themes.FirstOrDefault(c => string.Equals(c.Key, CustomTheme.KeyPrefix + id, StringComparison.OrdinalIgnoreCase))
            : null)
        ?? Match(Themes, _settings.Theme.ToString(), "Dark");

    /// <summary>テーマファイルが保存し直された・増えた・消えたとき：一覧を並べ直し、使っている自分のテーマを
    /// 当て直し、開いているエディタ・ターミナル・プレビューも塗り直す。</summary>
    private void RefreshUserThemes()
    {
        ComposeChoices();
        // 選択は setter を通さず戻す（通すと保存・再適用が走る）。一覧の差し替えで
        // コンボボックスが選択を null にしてくることがあるので、保存値から引き直す。
        foreach (var kind in Enum.GetValues<CustomThemeKind>()) OnPropertyChanged(ThemesNameOf(kind));
        ReadSelections();
        foreach (var kind in Enum.GetValues<CustomThemeKind>()) OnPropertyChanged(SelectedThemeNameOf(kind));

        if (_settings.UserTheme is { } id)
        {
            if (UserThemes.TryGet(CustomThemeKind.App, CustomTheme.KeyPrefix + id) is { } user) _themeManager.ApplyTheme(user);
            else _themeManager.ApplyTheme(_settings.Theme);   // 消した・壊したときは直前の同梱テーマで見せる（設定は残す）
        }
        Status = UserThemes.Errors.Count == 0 ? "テーマを読み直しました" : "読めなかったテーマがあります";
        AppearanceChanged?.Invoke();
    }

    /// <summary>自分のテーマをその種類の欄で選ぶ（編集画面の「保存して使う」）。</summary>
    public void UseUserTheme(CustomThemeKind kind, string id)
    {
        UserThemes.Reload();
        RefreshUserThemes();
        var key = CustomTheme.KeyPrefix + id;
        if (ThemesOf(kind).FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)) is not { } choice) return;
        switch (kind)
        {
            case CustomThemeKind.App: SelectedTheme = choice; break;
            case CustomThemeKind.Editor: SelectedEditorTheme = choice; break;
            case CustomThemeKind.Terminal: SelectedTerminalTheme = choice; break;
            default: SelectedPreviewTheme = choice; break;
        }
    }

    /// <summary>いまその種類の欄で選んでいる選択肢の鍵（編集画面を開いたとき、どれを開くか・何をもとにするかに使う）。</summary>
    public string? SelectedKey(CustomThemeKind kind) => SelectedThemeOf(kind)?.Key;

    /// <summary>ファイルを部屋のエディタで開く（編集画面の「JSON を開く」）。</summary>
    public void RequestOpenFile(string path) => OpenFileRequested?.Invoke(path);

    [RelayCommand]
    private void OpenUserThemesFolder()
    {
        try
        {
            foreach (var schema in ThemeSchemas.All) Directory.CreateDirectory(UserThemes.FolderFor(schema.Kind));
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{UserThemes.Folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Status = $"フォルダーを開けませんでした: {ex.Message}";
        }
    }
}
