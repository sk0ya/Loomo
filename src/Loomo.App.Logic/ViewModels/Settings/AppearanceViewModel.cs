using CommunityToolkit.Mvvm.ComponentModel;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>外観（カラーテーマ・アクセント・各ペインの配色／フォント）の設定パネルの ViewModel。
/// アプリ全体・エディタ・ターミナル・Markdownプレビューの配色は同じ欄（<see cref="ThemeFieldViewModel"/>）で選ぶ。選択は共有の <see cref="LoomoSettings"/>（Singleton）へ書き戻して
/// 即時適用＋<c>settings.json</c> へ永続化する。アプリ全体テーマは <see cref="ThemeManager"/> 経由、その他の
/// ペインは <see cref="AppearanceChanged"/> でホスト（ShellWindow）へ即時反映を促す。</summary>
public sealed partial class AppearanceViewModel : ObservableObject
{
    private readonly LoomoSettings _settings;
    private readonly SettingsStore _store;
    private readonly ThemeManager _themeManager;
    private readonly UiFontManager _UiFontManager;

    /// <summary>アプリ全体のカラーテーマの選択肢（<see cref="BuiltInThemes"/> と自分のテーマ）。</summary>
    public IReadOnlyList<PresetSwatch> Themes { get; private set; }

    /// <summary>アクセントカラーの選択肢。先頭は「テーマ既定」（Hex 空）。</summary>
    public IReadOnlyList<AccentSwatch> Accents { get; }

    /// <summary>エディタの配色テーマの選択肢。</summary>
    public IReadOnlyList<PresetSwatch> EditorThemes { get; private set; }

    /// <summary>Markdownプレビューの配色テーマの選択肢。</summary>
    public IReadOnlyList<PresetSwatch> PreviewThemes { get; private set; }

    /// <summary>ターミナルの配色テーマの選択肢。</summary>
    public IReadOnlyList<PresetSwatch> TerminalThemes { get; private set; }

    /// <summary>アプリ UI 全体の基準フォントサイズ（本文の px）の選択肢。既定は 16px。</summary>
    public IReadOnlyList<Choice<double>> FontSizes { get; } =
    [
        new(12, "12 px"),
        new(13, "13 px"),
        new(14, "14 px"),
        new(15, "15 px"),
        new(16, "16 px（既定）"),
        new(17, "17 px"),
        new(18, "18 px"),
        new(20, "20 px"),
        new(22, "22 px"),
    ];

    /// <summary>「機能をペインに前面表示する」ときの配置の振る舞いの選択肢（メイン／サブ／ループ）。</summary>
    public IReadOnlyList<Choice<PaneOpenBehavior>> PaneOpenBehaviors { get; } =
    [
        new(PaneOpenBehavior.Main, "メイン（左上と入れ替え・従来）"),
        new(PaneOpenBehavior.Sub,  "サブ（サブと入れ替え・無ければメインの隣へ追加）"),
        new(PaneOpenBehavior.Loop, "ループ（サブに表示・サブ起点ならメインへ繰り上げ）"),
    ];

    /// <summary>サブペインをメインのどちら側に置くか（横に並べる＝右／縦に並べる＝下）の選択肢。</summary>
    public IReadOnlyList<Choice<PaneSubDirection>> PaneSubDirections { get; } =
    [
        new(PaneSubDirection.Horizontal, "横に並べる（サブ＝右・既定）"),
        new(PaneSubDirection.Vertical,   "縦に並べる（サブ＝下）"),
    ];

    /// <summary>袖（右端のミニチュア一覧）の列数の選択肢。</summary>
    public IReadOnlyList<Choice<int>> WingColumnChoices { get; } =
    [
        new(1, "1列（既定）"),
        new(2, "2列（枚数優先・カードは小さくなる）"),
    ];

    /// <summary>コンボボックスで選択中の各項目。<c>SelectedItem</c> に双方向バインドする。</summary>
    [ObservableProperty] private PresetSwatch _selectedTheme;
    [ObservableProperty] private AccentSwatch? _selectedAccent;
    [ObservableProperty] private PresetSwatch _selectedEditorTheme;
    [ObservableProperty] private PresetSwatch _selectedPreviewTheme;
    [ObservableProperty] private PresetSwatch _selectedTerminalTheme;
    [ObservableProperty] private Choice<PaneOpenBehavior> _selectedPaneOpenBehavior;
    [ObservableProperty] private Choice<PaneSubDirection> _selectedPaneSubDirection;
    [ObservableProperty] private Choice<int> _selectedWingColumns;
    [ObservableProperty] private Choice<double> _selectedFontSize;

    /// <summary>アクセントカラーの上書き（"#RRGGBB"）。空ならテーマ既定。コンボボックスと任意指定の入力欄で共有する。</summary>
    [ObservableProperty] private string _accentColor = "";

    [ObservableProperty] private string _status = "";

    [ObservableProperty] private string _editorFontFamily = "";
    [ObservableProperty] private string _editorFontSize = "";
    [ObservableProperty] private string _terminalFontFamily = "";
    [ObservableProperty] private string _terminalFontSize = "";
    [ObservableProperty] private bool _terminalFontLigatures;
    [ObservableProperty] private bool _terminalLineTimeOnHover;
    /// <summary>ターミナルのシェルを常駐ホストに持たせるか（§34）。外観ではないが、ターミナル設定の画面が
    /// この VM に載っているので同居させる。効くのは次に作るタブから（今のタブの持ち主は変えない）。</summary>
    [ObservableProperty] private bool _persistentTerminalSessions;
    [ObservableProperty] private bool _notifyLongTerminalCommands;
    [ObservableProperty] private bool _claudeCodeIdeIntegration;
    [ObservableProperty] private bool _claudeReadsTerminalOutput;
    [ObservableProperty] private bool _claudeParallelWork;

    /// <summary>アクセント上書きを反映中の再入を防ぐフラグ（コンボ選択 ⇄ AccentColor の往復ループ回避）。</summary>
    private bool _syncingAccent;

    /// <summary>エディタ／プレビュー／ターミナルの配色・フォント設定が変わったときに発火する。
    /// ホスト（ShellWindow）が購読し、開いているタブやプレビューへ即時反映する。</summary>
    public event Action? AppearanceChanged;

    public AppearanceViewModel(LoomoSettings settings, SettingsStore store, ThemeManager themeManager,
        UiFontManager UiFontManager)
    {
        _settings = settings;
        _store = store;
        _themeManager = themeManager;
        _UiFontManager = UiFontManager;
        AppThemeField = new(this, CustomThemeKind.App, "カラーテーマ",
            "アプリの画面（サイドバー・パネル・設定など）の自分のテーマを作る・直す画面を開きます。作ったテーマは ★ 付きで一覧に並びます。");
        EditorThemeField = new(this, CustomThemeKind.Editor, "エディタのテーマ",
            "エディタの自分のテーマを作る・直す画面を開きます。作ったテーマは ★ 付きで一覧に並びます。");
        TerminalThemeField = new(this, CustomThemeKind.Terminal, "ターミナルのテーマ",
            "ターミナルの自分のテーマを作る・直す画面を開きます。作ったテーマは ★ 付きで一覧に並びます。");
        PreviewThemeField = new(this, CustomThemeKind.Preview, "Markdown プレビューのテーマ",
            "Markdown プレビューの自分のテーマを作る・直す画面を開きます。作ったテーマは ★ 付きで一覧に並びます。");

        // 色相順に並べる（青→紫→赤→橙→黄→緑→水色→無彩色）。同じ色相は明るい方を後ろに置く。
        Accents = new[]
        {
            new AccentSwatch("テーマ既定", ""),
            new AccentSwatch("ブルー",     "#FF0E639C"),
            new AccentSwatch("スカイ",     "#FF2F81F7"),
            new AccentSwatch("ネイビー",   "#FF1E40AF"),
            new AccentSwatch("インディゴ", "#FF4F46E5"),
            new AccentSwatch("ペリウィンクル","#FF6E7FD9"),
            new AccentSwatch("バイオレット","#FF7C3AED"),
            new AccentSwatch("ラベンダー", "#FFA78BFA"),
            new AccentSwatch("パープル",   "#FF8957E5"),
            new AccentSwatch("プラム",     "#FF8E4585"),
            new AccentSwatch("フクシア",   "#FFC026D3"),
            new AccentSwatch("マゼンタ",   "#FFBF4080"),
            new AccentSwatch("ピンク",     "#FFDB2777"),
            new AccentSwatch("サクラ",     "#FFE8879C"),
            new AccentSwatch("ワイン",     "#FF9F1239"),
            new AccentSwatch("ローズ",     "#FFE11D48"),
            new AccentSwatch("クリムゾン", "#FFB91C1C"),
            new AccentSwatch("レッド",     "#FFD13438"),
            new AccentSwatch("テラコッタ", "#FFC2562F"),
            new AccentSwatch("コーラル",   "#FFE2725B"),
            new AccentSwatch("オレンジ",   "#FFD9730D"),
            new AccentSwatch("チョコレート","#FF7B4A2A"),
            new AccentSwatch("アンバー",   "#FFB45309"),
            new AccentSwatch("ブロンズ",   "#FF9A6B3F"),
            new AccentSwatch("イエロー",   "#FFCA8A04"),
            new AccentSwatch("ゴールド",   "#FFD4A017"),
            new AccentSwatch("オリーブ",   "#FF6B8E23"),
            new AccentSwatch("ライム",     "#FF65A30D"),
            new AccentSwatch("セージ",     "#FF7D9A7A"),
            new AccentSwatch("グリーン",   "#FF2EA043"),
            new AccentSwatch("フォレスト", "#FF15803D"),
            new AccentSwatch("シーグリーン","#FF2E8B57"),
            new AccentSwatch("エメラルド", "#FF10B981"),
            new AccentSwatch("ティール",   "#FF1B9E8F"),
            new AccentSwatch("ピーコック", "#FF00758F"),
            new AccentSwatch("シアン",     "#FF0891B2"),
            new AccentSwatch("アクア",     "#FF22D3EE"),
            new AccentSwatch("スチール",   "#FF4682B4"),
            new AccentSwatch("スレート",   "#FF64748B"),
            new AccentSwatch("グラファイト","#FF4B5563"),
        };

        // 同梱のテーマの後ろに自分のテーマ（themes/*.json）を足す。保存し直すと並べ直す。
        ComposeChoices();
        UserThemes.Changed += () => Application.Current?.Dispatcher.BeginInvoke(RefreshUserThemes);

        ReadSelections();
    }

    /// <summary>設定が外（別のプロセスの設定画面）で変わった：選択へ写し、配色と文字サイズを当て直して、開いているタブへ反映させる。</summary>
    public void TakeInOutsideChange()
    {
        ReadSelections();
        OnPropertyChanged(string.Empty);
        var userTheme = _settings.UserTheme is { } id ? UserThemes.TryGet(CustomThemeKind.App, CustomTheme.KeyPrefix + id) : null;
        _themeManager.Apply(userTheme, _settings.Theme, _settings.AccentColor);
        _UiFontManager.Apply(UiFontManager.Effective(_settings.Appearance.UiFontSize));
        AppearanceChanged?.Invoke();
    }

#pragma warning disable MVVMTK0034 // 生成プロパティを避けて背面フィールドへ直接書くのが目的
    /// <summary>設定の値を選択へ写す。背面フィールドへ直接代入する（プロパティ setter を介さず OnXxxChanged を発火させない）。</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_selectedTheme), nameof(_selectedEditorTheme), nameof(_selectedPreviewTheme),
        nameof(_selectedTerminalTheme), nameof(_selectedPaneOpenBehavior), nameof(_selectedPaneSubDirection), nameof(_selectedWingColumns),
        nameof(_selectedFontSize))]
    private void ReadSelections()
    {
        var settings = _settings;
        var ap = settings.Appearance;
        _accentColor = settings.AccentColor ?? "";
        _selectedTheme = CurrentThemeChoice();
        _selectedAccent = Accents.FirstOrDefault(a => string.Equals(a.Hex, _accentColor, StringComparison.OrdinalIgnoreCase));
        _selectedEditorTheme = Match(EditorThemes, ap.EditorTheme, "Dracula");
        _selectedPreviewTheme = Match(PreviewThemes, ap.MarkdownPreviewTheme, "Dracula");
        _selectedTerminalTheme = Match(TerminalThemes, ap.TerminalTheme, "Dark");
        _selectedPaneOpenBehavior = PaneOpenBehaviors.FirstOrDefault(c => c.Value == settings.PaneOpenBehavior)
            ?? PaneOpenBehaviors[0];
        _selectedPaneSubDirection = PaneSubDirections.FirstOrDefault(c => c.Value == settings.PaneSubDirection)
            ?? PaneSubDirections[0];
        _selectedWingColumns = WingColumnChoices.FirstOrDefault(c => c.Value == ap.WingColumns)
            ?? WingColumnChoices[0];

        // 現在の基準フォントサイズ（未設定なら既定）に最も近いプリセットを選択に反映する。
        var effectiveSize = UiFontManager.Effective(ap.UiFontSize);
        _selectedFontSize = FontSizes.OrderBy(c => Math.Abs(c.Value - effectiveSize)).First();

        _editorFontFamily = ap.EditorFontFamily ?? "";
        _editorFontSize = ap.EditorFontSize > 0 ? ap.EditorFontSize.ToString("0.#") : "";
        _terminalFontFamily = ap.TerminalFontFamily ?? "";
        _terminalFontSize = ap.TerminalFontSize > 0 ? ap.TerminalFontSize.ToString("0.#") : "";
        _terminalFontLigatures = ap.TerminalFontLigatures;
        _terminalLineTimeOnHover = ap.TerminalLineTimeOnHover;
        _persistentTerminalSessions = _settings.PersistentTerminalSessions;
        _notifyLongTerminalCommands = _settings.NotifyLongTerminalCommands;
        _claudeCodeIdeIntegration = _settings.ClaudeCodeIdeIntegration;
        _claudeReadsTerminalOutput = _settings.ClaudeReadsTerminalOutput;
        _claudeParallelWork = _settings.ClaudeParallelWork;
    }
#pragma warning restore MVVMTK0034

    /// <summary>Key が保存値と一致する選択肢を返す。無ければ <paramref name="fallback"/>（既定）。</summary>
    private static PresetSwatch Match(IReadOnlyList<PresetSwatch> choices, string? key, string fallback) =>
        choices.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase))
        ?? choices.First(c => c.Key == fallback);

    /// <summary>アプリ全体テーマ（設定の一覧で選んだ）：同じ名前のエディタ・ターミナル・プレビューのテーマも一緒に当てる。
    /// 保存は少し待ってから（矢印で送り続ける間は書かない）。仕組みは AppearanceViewModel.ThemeSet.cs。</summary>
    partial void OnSelectedThemeChanged(PresetSwatch value)
    {
        if (_applyingSet || value is null) return;
        SelectSet(value, SaveMode.Deferred);
    }

    /// <summary>アクセント：選択を <see cref="AccentColor"/> 経由で適用する（空=テーマ既定）。</summary>
    partial void OnSelectedAccentChanged(AccentSwatch? value)
    {
        if (_syncingAccent || value is null) return;
        AccentColor = value.Hex;
    }

    partial void OnSelectedEditorThemeChanged(PresetSwatch value) =>
        ChangeTheme(_settings.Appearance.EditorTheme, value, key => _settings.Appearance.EditorTheme = key, "エディタのテーマを変更しました");

    partial void OnSelectedPreviewThemeChanged(PresetSwatch value) =>
        ChangeTheme(_settings.Appearance.MarkdownPreviewTheme, value, key => _settings.Appearance.MarkdownPreviewTheme = key, "プレビューのテーマを変更しました");

    partial void OnSelectedTerminalThemeChanged(PresetSwatch value) =>
        ChangeTheme(_settings.Appearance.TerminalTheme, value, key => _settings.Appearance.TerminalTheme = key, "ターミナルのテーマを変更しました");

    private void ChangeTheme(string current, PresetSwatch? value, Action<string> write, string message)
    {
        // テーマひとそろいで当てている最中は ThemeSet.cs が保存・反映する。
        if (!_applyingSet && value is not null) Change(current, value.Key, write, message);
    }

    /// <summary>設定の値が変わったときだけ、書いて保存する。</summary>
    /// <param name="repaint">開いているエディタ・ターミナル・プレビュー（ホスト）へも反映を促す。</param>
    private void Change<T>(T current, T value, Action<T> write, string message, bool repaint = true)
    {
        if (EqualityComparer<T>.Default.Equals(current, value)) return;
        write(value);
        Persist(message);
        if (repaint) AppearanceChanged?.Invoke();
    }

    /// <summary>アクセント指定が変わったら検証して即時適用＆永続化。空ならテーマ既定へ戻す。
    /// 適用後はコンボボックスの選択（<see cref="SelectedAccent"/>）を一致するプリセット（無ければ null）へ同期する。</summary>
    partial void OnAccentColorChanged(string value)
    {
        var trimmed = value?.Trim() ?? "";
        var color = trimmed.Length == 0 ? null : trimmed;
        if (color is not null && !ThemeManager.IsValidColor(color))
        {
            Status = "無効なカラー指定です（例: #1E90FF）";
            // 入力欄を直前に適用済みの値へ戻し、表示と実際の配色のずれを残さない（エラー表示は保つ）。
            ReadSelections();
            OnPropertyChanged(nameof(AccentColor));
            return;
        }
        _settings.AccentColor = color;
        _themeManager.ApplyAccentColor(color);
        SyncAccentSelection(trimmed);
        PersistAppearance(color is null ? "アクセントをテーマ既定に戻しました" : "アクセントカラーを変更しました");
    }

    /// <summary>コンボボックスの選択を現在のアクセント値に合わせる（一致が無ければ null＝任意指定中）。
    /// 再入フラグで OnSelectedAccentChanged → AccentColor の往復を防ぐ。</summary>
    private void SyncAccentSelection(string hex)
    {
        _syncingAccent = true;
        SelectedAccent = Accents.FirstOrDefault(a => string.Equals(a.Hex, hex, StringComparison.OrdinalIgnoreCase));
        _syncingAccent = false;
    }

    /// <summary>ペイン前面表示の配置の振る舞い：選択を即時反映＆永続化する（<see cref="AppearanceChanged"/> は不要
    /// ＝次回の前面化から効くので、開いているタブの再描画は起こさない）。</summary>
    partial void OnSelectedPaneOpenBehaviorChanged(Choice<PaneOpenBehavior> value)
    {
        if (value is not null)
            Change(_settings.PaneOpenBehavior, value.Value, v => _settings.PaneOpenBehavior = v, "ペインの表示方法を変更しました", repaint: false);
    }

    /// <summary>サブペインの位置（横＝右／縦＝下）：選択を即時反映＆永続化する。既存の配置は動かさず、
    /// 次回の前面化（サブ／ループ）から効く。</summary>
    partial void OnSelectedPaneSubDirectionChanged(Choice<PaneSubDirection> value)
    {
        if (value is not null)
            Change(_settings.PaneSubDirection, value.Value, v => _settings.PaneSubDirection = v, value.Value == PaneSubDirection.Vertical
                ? "サブペインを下（縦に並べる）にしました" : "サブペインを右（横に並べる）にしました", repaint: false);
    }

    /// <summary>袖の列数：選択を即時反映＆永続化する。袖のカードはコードビハインドで幅を決めて組むため、
    /// <see cref="AppearanceChanged"/> でホスト（ShellWindow）に袖の組み直しを促す。</summary>
    partial void OnSelectedWingColumnsChanged(Choice<int> value)
    {
        if (value is not null)
            Change(_settings.Appearance.WingColumns, value.Value, v => _settings.Appearance.WingColumns = v, $"袖を{value.Value}列表示にしました");
    }

    /// <summary>アプリ UI の基準フォントサイズ：選択を即時適用＆永続化する。DynamicResource 参照のため
    /// 開いている画面へその場で反映される（エディタ／ターミナルの個別フォント設定とは連動しない）。
    /// 袖／俯瞰カードの名札のようにコードビハインドで <see cref="UiFontManager.Scaled"/> を使う箇所は
    /// DynamicResource が効かないため、<see cref="AppearanceChanged"/> でホストに組み直しを促す。</summary>
    partial void OnSelectedFontSizeChanged(Choice<double> value)
    {
        if (value is null || _settings.Appearance.UiFontSize == value.Value) return;
        _settings.Appearance.UiFontSize = value.Value;
        _UiFontManager.Apply(value.Value);
        PersistAppearance("文字サイズを変更しました");
    }

    partial void OnEditorFontFamilyChanged(string value)
    {
        _settings.Appearance.EditorFontFamily = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        PersistAppearance("エディタのフォントを変更しました");
    }

    partial void OnEditorFontSizeChanged(string value) =>
        ApplyFontSize(value, v => _settings.Appearance.EditorFontSize = v, nameof(EditorFontSize), "エディタのフォントサイズを変更しました");

    partial void OnTerminalFontFamilyChanged(string value)
    {
        _settings.Appearance.TerminalFontFamily = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        PersistAppearance("ターミナルのフォントを変更しました");
    }

    partial void OnTerminalFontSizeChanged(string value) =>
        ApplyFontSize(value, v => _settings.Appearance.TerminalFontSize = v, nameof(TerminalFontSize), "ターミナルのフォントサイズを変更しました");

    partial void OnTerminalFontLigaturesChanged(bool value) =>
        Change(_settings.Appearance.TerminalFontLigatures, value, v => _settings.Appearance.TerminalFontLigatures = v,
            value ? "ターミナルの合字を有効にしました" : "ターミナルの合字を無効にしました");

    partial void OnTerminalLineTimeOnHoverChanged(bool value) =>
        Change(_settings.Appearance.TerminalLineTimeOnHover, value, v => _settings.Appearance.TerminalLineTimeOnHover = v,
            value ? "ターミナルの行に出た時刻を出します" : "ターミナルの行に出た時刻を出しません");

    partial void OnClaudeReadsTerminalOutputChanged(bool value) =>
        Change(_settings.ClaudeReadsTerminalOutput, value, v => _settings.ClaudeReadsTerminalOutput = v, value
            ? "ターミナルの出力を Claude が読めるようにしました（次に起動した claude から）"
            : "ターミナルの出力を Claude に読ませないようにしました", repaint: false);

    partial void OnClaudeParallelWorkChanged(bool value) =>
        Change(_settings.ClaudeParallelWork, value, v => _settings.ClaudeParallelWork = v, value
            ? "独立した作業を Claude が並行して進めるようにしました（次に起動した claude から）"
            : "Claude に作業を分けさせないようにしました（次に起動した claude から）", repaint: false);

    partial void OnClaudeCodeIdeIntegrationChanged(bool value) =>
        Change(_settings.ClaudeCodeIdeIntegration, value, v => _settings.ClaudeCodeIdeIntegration = v, value
            ? "Claude Code との IDE 連携を有効にしました（Loomo の再起動後に効きます）"
            : "Claude Code との IDE 連携を無効にしました（Loomo の再起動後に効きます）", repaint: false);

    partial void OnNotifyLongTerminalCommandsChanged(bool value) =>
        Change(_settings.NotifyLongTerminalCommands, value, v => _settings.NotifyLongTerminalCommands = v, value
            ? "時間のかかったコマンドが見ていない間に終わったら知らせます"
            : "時間のかかったコマンドの終わりを知らせません", repaint: false);

    partial void OnPersistentTerminalSessionsChanged(bool value) =>
        Change(_settings.PersistentTerminalSessions, value, v => _settings.PersistentTerminalSessions = v, value
            ? "ターミナルを閉じても残すようにしました（次に開くタブから）"
            : "ターミナルを Loomo と一緒に終わらせるようにしました（次に開くタブから）", repaint: false);

    /// <summary>フォントサイズ入力を検証して設定へ反映する。空なら既定(0)へ、数値なら適用、
    /// 不正値は直前値へ戻す（<see cref="OnAccentColorChanged"/> と同じ戻し方）。</summary>
    private void ApplyFontSize(string value, Action<double> write, string propertyName, string message)
    {
        var trimmed = value?.Trim() ?? "";
        var size = 0d;
        if (trimmed.Length > 0 && (!double.TryParse(trimmed, out size) || size < 4 || size > 96))
        {
            Status = "無効なフォントサイズです（4〜96）";
            ReadSelections();
            OnPropertyChanged(propertyName);
            return;
        }
        write(size);
        PersistAppearance(trimmed.Length == 0 ? "フォントサイズを既定に戻しました" : message);
    }

    /// <summary>
    /// 設定オーバーレイ<b>の外</b>で変えた外観設定を保存する（EditorSupport ヘッダーのアウトライン／
    /// 発表モードのトグル）。これが無いと値は共有シングルトンの中だけに残り、次に誰かが別の外観設定を
    /// 保存したときに<b>ついでに</b>書かれる——つまり「再起動で戻ることもあるし残ることもある」になる。
    /// 状態メッセージは出さない（オーバーレイを開いていないので誰も読まない）。
    /// </summary>
    public void SaveOutsideOverlay() => SettingsStore.Change(_store, _settings);

    /// <summary>外観（エディタ/プレビュー/ターミナル）の変更を保存し、ホストへ即時反映を促す。</summary>
    private void PersistAppearance(string message)
    {
        Persist(message);
        AppearanceChanged?.Invoke();
    }

    private void Persist(string message) => Status = SettingsStore.SaveMessage(_store, _settings, message);

    /// <summary>配色プリセット1つ。コンボボックスの色チップ用の代表色（背景／アクセント／文字）を持つ。
    /// アプリ全体テーマ・エディタ・ターミナル・プレビューで共通。<see cref="Key"/> は永続化値／照合キー。</summary>
    public sealed record PresetSwatch(string Key, string Name, string Bg, string Accent, string Fg)
    {
        /// <summary>明色か（背景の明るさ。自分のテーマも同じ物差しで分ける）。</summary>
        public bool IsLight => CustomThemeFormat.IsLightBackground(CustomThemeFormat.Parse(Bg));
    }

    /// <summary>コンボボックスの選択肢1つ。<see cref="Value"/> が永続化値。</summary>
    public sealed record Choice<T>(T Value, string Name);

    /// <summary>アクセントのプリセット1つ。Hex が空文字なら「テーマ既定」。</summary>
    public sealed record AccentSwatch(string Name, string Hex);
}
