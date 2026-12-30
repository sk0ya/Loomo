using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Models;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.Services.Settings;

/// <summary>
/// <see cref="LoomoSettings"/> を <c>%APPDATA%/Loomo/settings.json</c> に永続化する。
/// APIキーは平文保存せず、DPAPI(<see cref="DataProtectionScope.CurrentUser"/>)で暗号化して書き出す。
/// DPAPI は Windows 専用（本アプリは WPF / Windows 専用なので問題なし）。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _filePath;

    public SettingsStore() : this(DefaultPath()) { }

    public SettingsStore(string filePath) => _filePath = filePath;

    public string FilePath => _filePath;

    public static string DefaultPath() => Path.Combine(
        LoomoDataPaths.Roaming, "settings.json");

    /// <summary>この Loomo が最後に読んだ・書いた設定。次に書くとき、ここから変わったところだけを当てる。</summary>
    private JsonObject? _known;

    /// <summary>保存済み設定を読み込み <paramref name="settings"/> に反映する。
    /// ファイルが無い・壊れている場合は既定値のままにして何もしない。</summary>
    public void Load(LoomoSettings settings)
    {
        try
        {
            if (ExclusiveFile.Read(_filePath) is { } json)
                JsonSerializer.Deserialize<PersistedSettings>(json, JsonOpts)?.ApplyTo(settings);
        }
        catch
        {
            // 破損時は既定のまま起動する
        }
        _known = ToJson(settings);
    }

    /// <summary>設定をファイルへ保存する。設定は<b>全体の情報</b>（同時に動くすべての Loomo が同じファイルを使う）なので、
    /// 丸ごとは書かず、この Loomo が変えた項目だけをいまのファイルへ当てる。別の Loomo が変えた項目は残る。</summary>
    public void Save(LoomoSettings settings)
    {
        var mine = ToJson(settings);
        ExclusiveFile.Update(_filePath, current => JsonThreeWay.Merge(_known, mine, Parse(current)).ToJsonString(JsonOpts));
        _known = mine;
    }

    /// <summary>別の Loomo が書いた設定を取り込む。返すのは中身の変わった項目（<c>settings.json</c> のいちばん外の名前）。
    /// 自分がまだ書いていない変更は残す。</summary>
    public IReadOnlySet<string> Reload(LoomoSettings settings)
    {
        JsonObject? file;
        try { file = Parse(ExclusiveFile.Read(_filePath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException) { return new HashSet<string>(); }
        var mine = ToJson(settings);
        if (file is null || JsonNode.DeepEquals(file, _known))
            return new HashSet<string>();
        try { JsonThreeWay.Merge(_known, mine, file).Deserialize<PersistedSettings>(JsonOpts)?.ApplyTo(settings); }
        catch (JsonException) { return new HashSet<string>(); }   // 手で書き換えている途中など。次の変更で読み直す
        _known = file;
        return ToJson(settings).Where(item => !JsonNode.DeepEquals(item.Value, mine[item.Key])).Select(item => item.Key).ToHashSet();
    }

    private static JsonObject ToJson(LoomoSettings settings)
        => (JsonObject)JsonSerializer.SerializeToNode(PersistedSettings.From(settings), JsonOpts)!;

    private static JsonObject? Parse(string? json)
    {
        try { return json is null ? null : JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }

    // ===== DPAPI helpers =====

    internal static string? Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return null;
        var bytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(plain), optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(bytes);
    }

    internal static string? Unprotect(string? cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return null;
        try
        {
            var bytes = ProtectedData.Unprotect(
                Convert.FromBase64String(cipher), optionalEntropy: null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null; // 別ユーザー/別マシン/破損では復号できない
        }
    }

    // ===== 永続化用DTO（APIキーは暗号化文字列で保持） =====

    private sealed class PersistedSettings
    {
        public AppTheme Theme { get; set; }
        public string? UserTheme { get; set; }
        public string? AccentColor { get; set; }

        /// <summary>機能をペインに前面表示するときの配置の振る舞い。null=旧設定（未指定）→ 既定（Main）を維持。</summary>
        public PaneOpenBehavior? PaneOpenBehavior { get; set; }

        /// <summary>サブペインの向き（横＝右／縦＝下）。null=旧設定（未指定）→ 既定（Horizontal）を維持。</summary>
        public PaneSubDirection? PaneSubDirection { get; set; }

        /// <summary>軌跡バーの表示ON/OFF。null=旧設定（未指定）→ 既定（表示）を維持。</summary>
        public bool? TrailVisible { get; set; }

        /// <summary>軌跡の展開ビューを開いているか。null=旧設定（未指定）→ 既定（閉じる）を維持。</summary>
        public bool? TrailExpanded { get; set; }

        /// <summary>Git ペインのコミット詳細の表示ON/OFF。null=旧設定（未指定）→ 既定（表示）を維持。</summary>
        public bool? GitCommitDetailVisible { get; set; }

        /// <summary>Diff ペインの一覧をフォルダー別に出すか。null=旧設定（未指定）→ 既定（分ける）を維持。</summary>
        public bool? DiffGroupFilesByFolder { get; set; }

        /// <summary>Git ペインのブランチ一覧列の表示ON/OFF。null=旧設定（未指定）→ 既定（表示）を維持。</summary>
        public bool? GitBranchColumnVisible { get; set; }

        /// <summary>Git ペインの本体の面（履歴／操作ログ）。null=旧設定（未指定）→ 既定（履歴）を維持。</summary>
        public string? GitSessionMode { get; set; }

        /// <summary>Git ペインのコミット一覧の列の並びと表示。null=旧設定（未指定）→ 既定（全列を既定の並び）を維持。</summary>
        public PersistedGitLogColumns? GitLogColumns { get; set; }

        /// <summary>Git ペインの幅。null=旧設定（未指定）→ 既定の幅を維持。</summary>
        public PersistedGitPaneLayout? GitLayout { get; set; }

        /// <summary>ブラウザのブックマークバーの表示ON/OFF。null=旧設定（未指定）→ 既定（表示）を維持。</summary>
        public bool? BrowserBookmarkBarVisible { get; set; }
        public int? BrowserTabSleepMinutes { get; set; }

        /// <summary>Claude にターミナルの出力を読ませるか（§45.5）。null=旧設定（未指定）→ 既定（切）を維持。</summary>
        public bool? ClaudeReadsTerminalOutput { get; set; }

        // 以下は設定画面で切り替えても保存されていなかった項目（2026-12-13 に足した）。null＝旧設定（未指定）→ 既定を維持。
        public bool? PersistentTerminalSessions { get; set; }
        public bool? NotifyLongTerminalCommands { get; set; }
        public bool? ClaudeCodeIdeIntegration { get; set; }
        public bool? ClaudeContinueOnBrokenMotion { get; set; }
        public bool? GitAutoFetch { get; set; }
        public bool? SelfUpdateFromSource { get; set; }
        public int? GitAutoFetchIntervalMinutes { get; set; }

        public PersistedVim? Vim { get; set; }
        public PersistedEditor? Editor { get; set; }
        public PersistedAppearance? Appearance { get; set; }
        public PersistedKeybindings? Keybindings { get; set; }
        public PersistedMouseGestures? MouseGestures { get; set; }
        public List<PersistedBrowserScript>? BrowserScripts { get; set; }
        public PersistedLsp? Lsp { get; set; }
        public PersistedActivityBar? ActivityBar { get; set; }
        public PersistedTabsPanel? TabsPanel { get; set; }
        public PersistedTodoTree? TodoTree { get; set; }
        public PersistedExplorer? Explorer { get; set; }
        public PersistedAzureDevOps? AzureDevOps { get; set; }

        public static PersistedSettings From(LoomoSettings s) => new()
        {
            Theme = s.Theme,
            UserTheme = s.UserTheme,
            AccentColor = s.AccentColor,
            PaneOpenBehavior = s.PaneOpenBehavior,
            PaneSubDirection = s.PaneSubDirection,
            TrailVisible = s.TrailVisible,
            TrailExpanded = s.TrailExpanded,
            GitCommitDetailVisible = s.GitCommitDetailVisible,
            DiffGroupFilesByFolder = s.DiffGroupFilesByFolder,
            GitBranchColumnVisible = s.GitBranchColumnVisible,
            GitSessionMode = s.GitSessionMode,
            GitLogColumns = PersistedGitLogColumns.From(s.GitLogColumns),
            GitLayout = PersistedGitPaneLayout.From(s.GitLayout),
            BrowserBookmarkBarVisible = s.BrowserBookmarkBarVisible,
            BrowserTabSleepMinutes = s.BrowserTabSleepMinutes,
            ClaudeReadsTerminalOutput = s.ClaudeReadsTerminalOutput,
            PersistentTerminalSessions = s.PersistentTerminalSessions,
            NotifyLongTerminalCommands = s.NotifyLongTerminalCommands,
            ClaudeCodeIdeIntegration = s.ClaudeCodeIdeIntegration,
            ClaudeContinueOnBrokenMotion = s.ClaudeContinueOnBrokenMotion,
            GitAutoFetch = s.GitAutoFetch,
            SelfUpdateFromSource = s.SelfUpdateFromSource,
            GitAutoFetchIntervalMinutes = s.GitAutoFetchIntervalMinutes,
            Vim = PersistedVim.From(s.Vim),
            Editor = PersistedEditor.From(s.Editor),
            Appearance = PersistedAppearance.From(s.Appearance),
            Keybindings = PersistedKeybindings.From(s.Keybindings),
            MouseGestures = PersistedMouseGestures.From(s.MouseGestures),
            BrowserScripts = s.BrowserScripts.Select(PersistedBrowserScript.From).ToList(),
            Lsp = PersistedLsp.From(s.Lsp),
            ActivityBar = PersistedActivityBar.From(s.ActivityBar),
            TabsPanel = PersistedTabsPanel.From(s.TabsPanel),
            TodoTree = PersistedTodoTree.From(s.TodoTree),
            Explorer = PersistedExplorer.From(s.Explorer),
            AzureDevOps = PersistedAzureDevOps.From(s.AzureDevOps),
        };

        public void ApplyTo(LoomoSettings s)
        {
            s.Theme = Theme;
            s.UserTheme = string.IsNullOrWhiteSpace(UserTheme) ? null : UserTheme;
            s.AccentColor = string.IsNullOrWhiteSpace(AccentColor) ? null : AccentColor;
            if (PaneOpenBehavior is { } pob) s.PaneOpenBehavior = pob; // 旧設定（null）は既定（Main）を維持
            if (PaneSubDirection is { } psd) s.PaneSubDirection = psd; // 旧設定（null）は既定（Horizontal＝右）を維持
            if (TrailVisible is { } trail) s.TrailVisible = trail; // 旧設定（null）は既定（表示）を維持
            if (TrailExpanded is { } trailExpanded) s.TrailExpanded = trailExpanded; // 同上（既定は閉じる）
            if (GitCommitDetailVisible is { } gitDetail) s.GitCommitDetailVisible = gitDetail; // 同上
            if (DiffGroupFilesByFolder is { } diffByFolder) s.DiffGroupFilesByFolder = diffByFolder; // 同上
            if (GitBranchColumnVisible is { } gitBranches) s.GitBranchColumnVisible = gitBranches; // 同上
            if (GitSessionMode is { Length: > 0 } gitMode) s.GitSessionMode = gitMode;           // 同上
            GitLogColumns?.ApplyTo(s.GitLogColumns);                                              // 同上
            GitLayout?.ApplyTo(s.GitLayout);                                                      // 同上
            if (BrowserBookmarkBarVisible is { } bookmarkBar) s.BrowserBookmarkBarVisible = bookmarkBar; // 同上
            if (BrowserTabSleepMinutes is { } sleep) s.BrowserTabSleepMinutes = Math.Max(0, sleep); // 無ければ既定（30 分）
            if (ClaudeReadsTerminalOutput is { } readsTerminal) s.ClaudeReadsTerminalOutput = readsTerminal; // 同上（既定は切）
            if (PersistentTerminalSessions is { } persistentTerminalSessionsValue) s.PersistentTerminalSessions = persistentTerminalSessionsValue;
            if (NotifyLongTerminalCommands is { } notifyLongTerminalCommandsValue) s.NotifyLongTerminalCommands = notifyLongTerminalCommandsValue;
            if (ClaudeCodeIdeIntegration is { } claudeCodeIdeIntegrationValue) s.ClaudeCodeIdeIntegration = claudeCodeIdeIntegrationValue;
            if (ClaudeContinueOnBrokenMotion is { } claudeContinueOnBrokenMotionValue) s.ClaudeContinueOnBrokenMotion = claudeContinueOnBrokenMotionValue;
            if (GitAutoFetch is { } gitAutoFetchValue) s.GitAutoFetch = gitAutoFetchValue;
            if (SelfUpdateFromSource is { } selfUpdateFromSourceValue) s.SelfUpdateFromSource = selfUpdateFromSourceValue;
            if (GitAutoFetchIntervalMinutes is { } gitAutoFetchIntervalMinutesValue) s.GitAutoFetchIntervalMinutes = gitAutoFetchIntervalMinutesValue;
            Vim?.ApplyTo(s.Vim);
            Editor?.ApplyTo(s.Editor); // 旧設定（null）は in-memory 既定を維持
            Appearance?.ApplyTo(s.Appearance); // 旧設定（null）は in-memory 既定を維持
            Keybindings?.ApplyTo(s.Keybindings); // 旧設定（null）は既定割り当て（上書き無し）を維持
            MouseGestures?.ApplyTo(s.MouseGestures); // 旧設定（null）は既定のジェスチャーを維持
            if (BrowserScripts is not null)
            {
                s.BrowserScripts.Clear();
                s.BrowserScripts.AddRange(BrowserScripts
                    .Where(b => !string.IsNullOrWhiteSpace(b.Id) && b.Id.StartsWith(BrowserScriptCommand.IdPrefix, StringComparison.Ordinal))
                    .Select(b => new BrowserScriptCommand { Id = b.Id!, Title = b.Title ?? "", Script = b.Script ?? "" }));
            }
            Lsp?.ApplyTo(s.Lsp);                 // 旧設定（null）は空（=促しを抑止しない）を維持
            ActivityBar?.ApplyTo(s.ActivityBar); // 旧設定（null）は空＝既定配置を維持
            TodoTree?.ApplyTo(s.TodoTree);
            TabsPanel?.ApplyTo(s.TabsPanel);     // 旧設定（null）は3種とも表示を維持
            Explorer?.ApplyTo(s.Explorer);       // 旧設定（null）は既定（まとめ表示 ON・既定ルール）を維持
            AzureDevOps?.ApplyTo(s.AzureDevOps); // 旧設定（null）は未設定のまま
        }
    }

    // ===== ActivityBar の配置・選択・開閉状態と区画の寸法。平文で保持。 =====

    // ===== TABS（タブ一覧）に出す種別。平文で保持。 =====

    private sealed class PersistedTodoTree
    {
        /// <summary>1 = 文書の既定が .md になった版（2026-11-20）。それより前は文書欄が既定の空欄のまま保存されていた。</summary>
        public int Format { get; set; }
        public bool GroupByTag { get; set; }
        public string? ExcludeGlob { get; set; }
        public string? CodeExtensions { get; set; }
        public string? DocumentExtensions { get; set; }
        public List<string>? HiddenTags { get; set; }
        public static PersistedTodoTree From(TodoTreeSettings settings) => new()
        {
            Format = 1,
            GroupByTag = settings.GroupByTag,
            ExcludeGlob = settings.ExcludeGlob,
            CodeExtensions = settings.CodeExtensions,
            DocumentExtensions = settings.DocumentExtensions,
            HiddenTags = settings.HiddenTags.ToList(),
        };
        public void ApplyTo(TodoTreeSettings settings)
        {
            settings.GroupByTag = GroupByTag;
            settings.ExcludeGlob = ExcludeGlob ?? "";
            settings.CodeExtensions = CodeExtensions ?? TodoTreeSettings.DefaultCodeExtensions;
            // 旧版の空欄は「既定のまま」だったので、新しい既定（.md）へ上げる。
            settings.DocumentExtensions = DocumentExtensions is null || (Format < 1 && DocumentExtensions.Length == 0)
                ? TodoTreeSettings.DefaultDocumentExtensions : DocumentExtensions;
            settings.HiddenTags = HiddenTags?.Where(t => t is "TODO" or "FIXME" or "HACK" or "NOTE").Distinct().ToList() ?? new();
        }
    }

    // ===== Git コミット一覧の列。ID の解釈（未知の ID を捨てる等）は読む側（App）が行う。 =====

    private sealed class PersistedGitLogColumns
    {
        public List<string>? Order { get; set; }
        public List<string>? Hidden { get; set; }

        public static PersistedGitLogColumns From(GitLogColumnSettings c) => new()
        {
            Order = c.Order.ToList(),
            Hidden = c.Hidden.ToList(),
        };

        // 既存インスタンスを書き換える（DI シングルトンの参照を保つため置き換えない）。
        public void ApplyTo(GitLogColumnSettings c)
        {
            c.Order = Order?.Where(id => !string.IsNullOrWhiteSpace(id)).ToList() ?? new();
            c.Hidden = Hidden?.Where(id => !string.IsNullOrWhiteSpace(id)).ToList() ?? new();
        }
    }

    // ===== Git ペインの幅。範囲外の値の扱い（列の最小幅など）は読む側（App）が行う。 =====

    private sealed class PersistedGitPaneLayout
    {
        public double? BranchColumnWidth { get; set; }
        public double? CommitDetailRatio { get; set; }
        public double? ReflogDetailWidth { get; set; }
        public double? GraphWidth { get; set; }
        public Dictionary<string, double>? LogColumnWidths { get; set; }

        public static PersistedGitPaneLayout From(GitPaneLayoutSettings l) => new()
        {
            BranchColumnWidth = l.BranchColumnWidth,
            CommitDetailRatio = l.CommitDetailRatio,
            ReflogDetailWidth = l.ReflogDetailWidth,
            GraphWidth = l.GraphWidth,
            LogColumnWidths = new Dictionary<string, double>(l.LogColumnWidths),
        };

        // 既存インスタンスを書き換える（DI シングルトンの参照を保つため置き換えない）。
        // 手書きで壊れた値（0 以下・NaN）は既定へ落とす。
        public void ApplyTo(GitPaneLayoutSettings l)
        {
            l.BranchColumnWidth = Valid(BranchColumnWidth);
            l.CommitDetailRatio = CommitDetailRatio is { } r && r > 0 && r < 1 ? r : null;
            l.ReflogDetailWidth = Valid(ReflogDetailWidth);
            l.GraphWidth = Valid(GraphWidth);
            l.LogColumnWidths = (LogColumnWidths ?? new())
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && Valid(pair.Value) is not null)
                .ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        private static double? Valid(double? value)
            => value is { } v && double.IsFinite(v) && v > 0 ? v : null;
    }

    private sealed class PersistedTabsPanel
    {
        public bool ShowEditor { get; set; } = true;
        public bool ShowBrowser { get; set; } = true;
        public bool GroupBrowserByDomain { get; set; }
        public bool ShowTerminal { get; set; } = true;

        // 以下は設定画面で切り替えても保存されていなかった項目（2026-12-13 に足した）。null＝旧設定（未指定）→ 既定を維持。
        public bool? ShowViewer { get; set; }
        public bool? AutoShelve { get; set; }
        public int? AutoShelveLimit { get; set; }

        public static PersistedTabsPanel From(TabsPanelSettings t) => new()
        {
            ShowEditor = t.ShowEditor,
            ShowBrowser = t.ShowBrowser,
            GroupBrowserByDomain = t.GroupBrowserByDomain,
            ShowTerminal = t.ShowTerminal,
            ShowViewer = t.ShowViewer,
            AutoShelve = t.AutoShelve,
            AutoShelveLimit = t.AutoShelveLimit,
        };

        // 既存インスタンスを書き換える（DI シングルトンの参照を保つため置き換えない）。
        public void ApplyTo(TabsPanelSettings t)
        {
            t.ShowEditor = ShowEditor;
            t.ShowBrowser = ShowBrowser;
            t.GroupBrowserByDomain = GroupBrowserByDomain;
            t.ShowTerminal = ShowTerminal;
            if (ShowViewer is { } showViewerValue) t.ShowViewer = showViewerValue;
            if (AutoShelve is { } autoShelveValue) t.AutoShelve = autoShelveValue;
            if (AutoShelveLimit is { } autoShelveLimitValue) t.AutoShelveLimit = autoShelveLimitValue;
        }
    }

    // ===== エクスプローラー（関連ファイルのまとめ表示）。平文で保持。 =====

    private sealed class PersistedExplorer
    {
        public bool FileNestingEnabled { get; set; } = true;

        /// <summary>親のパターン → 子のパターン（カンマ区切り）。VS Code の
        /// <c>explorer.fileNesting.patterns</c> と同じ形の JSON オブジェクトで書く（並び順が優先順位）。
        /// null＝旧設定（未指定）→ 既定ルールを維持。空オブジェクトは「何もまとめない」として尊重する。</summary>
        public Dictionary<string, string>? FileNestingPatterns { get; set; }

        public static PersistedExplorer From(ExplorerSettings e)
        {
            var patterns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in e.FileNestingPatterns)
                if (!string.IsNullOrWhiteSpace(key))
                    patterns[key] = value ?? "";
            return new() { FileNestingEnabled = e.FileNestingEnabled, FileNestingPatterns = patterns };
        }

        // 既存インスタンスを書き換える（DI シングルトンの参照を保つため置き換えない）。
        public void ApplyTo(ExplorerSettings e)
        {
            e.FileNestingEnabled = FileNestingEnabled;
            if (FileNestingPatterns is null) return;
            e.FileNestingPatterns.Clear();
            foreach (var (key, value) in FileNestingPatterns)
                if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
                    e.FileNestingPatterns.Add(new(key.Trim(), value.Trim()));
        }
    }

    private sealed class PersistedActivityBar
    {
        public string PrimarySelection { get; set; } = "explorer";
        public string SecondarySelection { get; set; } = "tabs";
        public bool PrimaryVisible { get; set; } = true;
        public bool SecondaryVisible { get; set; } = true;
        public double SidebarWidth { get; set; } = 220;
        public double SecondaryHeight { get; set; } = 200;

        /// <summary>上段バーの項目 Id（上から順）。</summary>
        public List<string> Primary { get; set; } = new();

        /// <summary>中段バーの項目 Id（上から順）。</summary>
        public List<string> Secondary { get; set; } = new();

        public static PersistedActivityBar From(ActivityBarSettings a) => new()
        {
            PrimarySelection = a.PrimarySelection,
            SecondarySelection = a.SecondarySelection,
            PrimaryVisible = a.PrimaryVisible,
            SecondaryVisible = a.SecondaryVisible,
            SidebarWidth = a.SidebarWidth,
            SecondaryHeight = a.SecondaryHeight,
            Primary = a.Primary.ToList(),
            Secondary = a.Secondary.ToList(),
        };

        // 既存インスタンスを書き換える（DI シングルトンの参照を保つため置き換えない）。
        public void ApplyTo(ActivityBarSettings a)
        {
            a.PrimarySelection = PrimarySelection;
            a.SecondarySelection = SecondarySelection;
            a.PrimaryVisible = PrimaryVisible;
            a.SecondaryVisible = SecondaryVisible;
            a.SidebarWidth = SidebarWidth;
            a.SecondaryHeight = SecondaryHeight;
            Fill(a.Primary, Primary);
            Fill(a.Secondary, Secondary);
        }

        private static void Fill(List<string> target, List<string>? source)
        {
            target.Clear();
            if (source is null) return;
            foreach (var id in source)
                if (!string.IsNullOrWhiteSpace(id))
                    target.Add(id.Trim());
        }
    }

    // ===== Azure DevOps 連携。組織だけ。平文で保持組織 URL・プロジェクト・PR 対象（TaskAzure と同じ項目）。PAT は資格情報マネージャーが持つ。 =====

    private sealed class PersistedAzureDevOps
    {
        public string? OrganizationUrl { get; set; }
        public string? Project { get; set; }
        public List<AzureDevOpsPrTargetSettings>? PrTargets { get; set; }

        public static PersistedAzureDevOps From(AzureDevOpsSettings a) => new()
        {
            OrganizationUrl = a.OrganizationUrl,
            Project = a.Project,
            PrTargets = a.PrTargets.Select(t => new AzureDevOpsPrTargetSettings { Project = t.Project, Repository = t.Repository }).ToList(),
        };

        // 既存インスタンスを書き換える（DI シングルトンの参照を保つため置き換えない）。
        public void ApplyTo(AzureDevOpsSettings a)
        {
            a.OrganizationUrl = OrganizationUrl?.Trim() ?? "";
            a.Project = Project?.Trim() ?? "";
            a.PrTargets.Clear();
            foreach (var t in PrTargets ?? [])
                if (!string.IsNullOrWhiteSpace(t.Project) && !string.IsNullOrWhiteSpace(t.Repository))
                    a.PrTargets.Add(new AzureDevOpsPrTargetSettings { Project = t.Project.Trim(), Repository = t.Repository.Trim() });
        }
    }

    // ===== LSP の UI 設定。促しバーを「今後表示しない」拡張子だけ。平文で保持。 =====

    private sealed class PersistedLsp
    {
        /// <summary>促しバーで「今後表示しない」を選んだ拡張子（先頭ドット付き・小文字）。</summary>
        public List<string> DismissedPromptExtensions { get; set; } = new();

        /// <summary>ファイル移動時の参照更新（確認する／常に／しない）。旧設定（null）は既定＝確認する。</summary>
        public FileMoveReferenceUpdate? UpdateReferencesOnFileMove { get; set; }

        public static PersistedLsp From(LspSettings l) => new()
        {
            DismissedPromptExtensions = l.DismissedPromptExtensions.ToList(),
            UpdateReferencesOnFileMove = l.UpdateReferencesOnFileMove,
        };

        // 既存インスタンスを書き換える（DI シングルトンの参照を保つため置き換えない）。
        public void ApplyTo(LspSettings l)
        {
            l.UpdateReferencesOnFileMove = UpdateReferencesOnFileMove is { } mode && Enum.IsDefined(mode)
                ? mode
                : FileMoveReferenceUpdate.Prompt;
            l.DismissedPromptExtensions.Clear();
            if (DismissedPromptExtensions is null) return;
            foreach (var ext in DismissedPromptExtensions)
                if (!string.IsNullOrWhiteSpace(ext))
                    l.DismissedPromptExtensions.Add(ext.Trim().ToLowerInvariant());
        }
    }

    // ===== キーボードショートカットの上書き。平文で保持（秘匿情報ではない）。 =====

    private sealed class PersistedKeybindings
    {
        /// <summary>コマンド Id → ジェスチャ表記。既定と異なるものだけ。</summary>
        public Dictionary<string, string> Overrides { get; set; } = new();

        public static PersistedKeybindings From(KeybindingSettings k) => new()
        {
            Overrides = new Dictionary<string, string>(k.Overrides),
        };

        // 既存インスタンスを書き換える（DI シングルトンの参照を保つため置き換えない）。
        public void ApplyTo(KeybindingSettings k)
        {
            k.Overrides.Clear();
            if (Overrides is null) return;
            foreach (var (id, gesture) in Overrides)
                k.Overrides[id] = gesture;
        }
    }

    // ===== ブラウザのマウスジェスチャー（§24.105）。表は丸ごと保持（既定から外したものも残すため）。 =====

    private sealed class PersistedMouseGestures
    {
        public bool Enabled { get; set; } = true;
        public Dictionary<string, string>? Bindings { get; set; }

        public static PersistedMouseGestures From(MouseGestureSettings g) => new()
        {
            Enabled = g.Enabled,
            Bindings = new Dictionary<string, string>(g.Bindings),
        };

        public void ApplyTo(MouseGestureSettings g)
        {
            g.Enabled = Enabled;
            if (Bindings is null) return;   // 表が無い＝既定のまま
            g.Bindings.Clear();
            foreach (var (gesture, id) in Bindings)
                g.Bindings[gesture] = id;
        }
    }

    // ===== ブラウザのスクリプトのコマンド（§24.106）。 =====

    private sealed class PersistedBrowserScript
    {
        public string? Id { get; set; }
        public string? Title { get; set; }
        public string? Script { get; set; }

        public static PersistedBrowserScript From(BrowserScriptCommand c) => new() { Id = c.Id, Title = c.Title, Script = c.Script };
    }

    // ===== 外観（エディタ/プレビュー/ターミナルの配色・フォント）。平文で保持。 =====

    private sealed class PersistedAppearance
    {
        public string? EditorTheme { get; set; }
        public string? EditorFontFamily { get; set; }
        public double EditorFontSize { get; set; }
        public string? MarkdownPreviewTheme { get; set; }
        public string? TerminalTheme { get; set; }
        public string? TerminalFontFamily { get; set; }
        public double TerminalFontSize { get; set; }
        public double UiFontSize { get; set; }

        /// <summary>袖の列数（1／2）。0＝旧設定（未指定）→ 既定（1列）を維持。</summary>
        public int WingColumns { get; set; }

        // 以下は設定画面で切り替えても保存されていなかった項目（2026-12-13 に足した）。null＝旧設定（未指定）→ 既定を維持。
        public bool? MarkdownSlideMode { get; set; }
        public bool? MarkdownOutlineVisible { get; set; }
        public bool? EditorOutlineVisible { get; set; }
        public bool? TerminalFontLigatures { get; set; }
        public bool? TerminalLineTimeOnHover { get; set; }

        public static PersistedAppearance From(AppearanceSettings a) => new()
        {
            EditorTheme = a.EditorTheme,
            EditorFontFamily = a.EditorFontFamily,
            EditorFontSize = a.EditorFontSize,
            MarkdownPreviewTheme = a.MarkdownPreviewTheme,
            TerminalTheme = a.TerminalTheme,
            TerminalFontFamily = a.TerminalFontFamily,
            TerminalFontSize = a.TerminalFontSize,
            MarkdownSlideMode = a.MarkdownSlideMode,
            MarkdownOutlineVisible = a.MarkdownOutlineVisible,
            EditorOutlineVisible = a.EditorOutlineVisible,
            TerminalFontLigatures = a.TerminalFontLigatures,
            TerminalLineTimeOnHover = a.TerminalLineTimeOnHover,
            UiFontSize = a.UiFontSize,
            WingColumns = a.WingColumns,
        };

        public void ApplyTo(AppearanceSettings a)
        {
            if (!string.IsNullOrWhiteSpace(EditorTheme)) a.EditorTheme = EditorTheme;
            a.EditorFontFamily = string.IsNullOrWhiteSpace(EditorFontFamily) ? null : EditorFontFamily;
            if (EditorFontSize > 0) a.EditorFontSize = EditorFontSize;
            if (!string.IsNullOrWhiteSpace(MarkdownPreviewTheme)) a.MarkdownPreviewTheme = MarkdownPreviewTheme;
            if (!string.IsNullOrWhiteSpace(TerminalTheme)) a.TerminalTheme = TerminalTheme;
            a.TerminalFontFamily = string.IsNullOrWhiteSpace(TerminalFontFamily) ? null : TerminalFontFamily;
            if (TerminalFontSize > 0) a.TerminalFontSize = TerminalFontSize;
            if (MarkdownSlideMode is { } markdownSlideModeValue) a.MarkdownSlideMode = markdownSlideModeValue;
            if (MarkdownOutlineVisible is { } markdownOutlineVisibleValue) a.MarkdownOutlineVisible = markdownOutlineVisibleValue;
            if (EditorOutlineVisible is { } editorOutlineVisibleValue) a.EditorOutlineVisible = editorOutlineVisibleValue;
            if (TerminalFontLigatures is { } terminalFontLigaturesValue) a.TerminalFontLigatures = terminalFontLigaturesValue;
            if (TerminalLineTimeOnHover is { } terminalLineTimeOnHoverValue) a.TerminalLineTimeOnHover = terminalLineTimeOnHoverValue;
            if (UiFontSize > 0) a.UiFontSize = UiFontSize;
            if (WingColumns > 0) a.WingColumns = WingColumns;   // 0＝旧設定（未指定）は既定（1列）のまま
        }
    }

    // ===== Vim エディタ設定。平文で保持（秘匿情報ではない）。 =====

    private sealed class PersistedVim
    {
        public bool Enabled { get; set; } = false;

        public static PersistedVim From(VimSettings v) => new()
        {
            Enabled = v.Enabled,
        };

        public void ApplyTo(VimSettings v)
        {
            v.Enabled = Enabled;
        }
    }

    // ===== 埋め込みエディタの表示設定。平文で保持（秘匿情報ではない）。 =====

    private sealed class PersistedEditor
    {
        public bool HighlightWhitespace { get; set; } = true;
        public bool ShowLineNumbers { get; set; } = true;
        public bool RelativeLineNumbers { get; set; }
        public bool HighlightCurrentLine { get; set; } = true;
        public bool WordWrap { get; set; }
        public bool ShowMinimap { get; set; }
        public bool ShowIndentGuides { get; set; }
        public bool CollapseUsingsOnOpen { get; set; }
        public bool FormatOnSave { get; set; }
        public List<string>? FormatOnSaveExcludedExtensions { get; set; }
        public bool ApplyEditorConfigOnSave { get; set; } = true;
        public bool AutoClosePairs { get; set; }
        public bool LinkedEditing { get; set; } = true;
        public bool ShowInlayHints { get; set; }
        public bool InlineSuggest { get; set; } = true;
        public bool StickyLines { get; set; } = true;
        public bool ShowBreadcrumb { get; set; } = true;
        public bool YankHighlight { get; set; } = true;
        public bool RainbowBrackets { get; set; } = true;
        public bool SmoothScrolling { get; set; } = true;
        public int TabWidth { get; set; } = 2;
        public bool UseSpacesForTab { get; set; } = true;

        // 以下は設定画面で切り替えても保存されていなかった項目（2026-12-13 に足した）。null＝旧設定（未指定）→ 既定を維持。
        public bool? ShowCaretLineBlame { get; set; }
        public bool? PersistUndoHistory { get; set; }
        public string? ImagePasteDirectory { get; set; }
        public string? ImagePasteFileName { get; set; }
        public string? ImagePasteAltText { get; set; }

        public static PersistedEditor From(EditorSettings e) => new()
        {
            HighlightWhitespace = e.HighlightWhitespace,
            ShowLineNumbers = e.ShowLineNumbers,
            RelativeLineNumbers = e.RelativeLineNumbers,
            HighlightCurrentLine = e.HighlightCurrentLine,
            WordWrap = e.WordWrap,
            ShowMinimap = e.ShowMinimap,
            ShowIndentGuides = e.ShowIndentGuides,
            CollapseUsingsOnOpen = e.CollapseUsingsOnOpen,
            FormatOnSave = e.FormatOnSave,
            FormatOnSaveExcludedExtensions = [.. e.FormatOnSaveExcludedExtensions],
            ApplyEditorConfigOnSave = e.ApplyEditorConfigOnSave,
            AutoClosePairs = e.AutoClosePairs,
            LinkedEditing = e.LinkedEditing,
            ShowInlayHints = e.ShowInlayHints,
            InlineSuggest = e.InlineSuggest,
            StickyLines = e.StickyLines,
            ShowBreadcrumb = e.ShowBreadcrumb,
            YankHighlight = e.YankHighlight,
            RainbowBrackets = e.RainbowBrackets,
            SmoothScrolling = e.SmoothScrolling,
            ShowCaretLineBlame = e.ShowCaretLineBlame,
            PersistUndoHistory = e.PersistUndoHistory,
            ImagePasteDirectory = e.ImagePasteDirectory,
            ImagePasteFileName = e.ImagePasteFileName,
            ImagePasteAltText = e.ImagePasteAltText,
            TabWidth = e.TabWidth,
            UseSpacesForTab = e.UseSpacesForTab,
        };

        public void ApplyTo(EditorSettings e)
        {
            e.HighlightWhitespace = HighlightWhitespace;
            e.ShowLineNumbers = ShowLineNumbers;
            e.RelativeLineNumbers = RelativeLineNumbers;
            e.HighlightCurrentLine = HighlightCurrentLine;
            e.WordWrap = WordWrap;
            e.ShowMinimap = ShowMinimap;
            e.ShowIndentGuides = ShowIndentGuides;
            e.CollapseUsingsOnOpen = CollapseUsingsOnOpen;
            e.FormatOnSave = FormatOnSave;
            e.FormatOnSaveExcludedExtensions = FormatOnSaveExcludedExtensions is { } excluded ? [.. excluded] : new();
            e.ApplyEditorConfigOnSave = ApplyEditorConfigOnSave;
            e.AutoClosePairs = AutoClosePairs;
            e.LinkedEditing = LinkedEditing;
            e.ShowInlayHints = ShowInlayHints;
            e.InlineSuggest = InlineSuggest;
            e.StickyLines = StickyLines;
            e.ShowBreadcrumb = ShowBreadcrumb;
            e.YankHighlight = YankHighlight;
            e.RainbowBrackets = RainbowBrackets;
            e.SmoothScrolling = SmoothScrolling;
            if (ShowCaretLineBlame is { } showCaretLineBlameValue) e.ShowCaretLineBlame = showCaretLineBlameValue;
            if (PersistUndoHistory is { } persistUndoHistoryValue) e.PersistUndoHistory = persistUndoHistoryValue;
            if (ImagePasteDirectory is { } imagePasteDirectoryValue) e.ImagePasteDirectory = imagePasteDirectoryValue;
            if (ImagePasteFileName is { } imagePasteFileNameValue) e.ImagePasteFileName = imagePasteFileNameValue;
            if (ImagePasteAltText is { } imagePasteAltTextValue) e.ImagePasteAltText = imagePasteAltTextValue;
            e.TabWidth = TabWidth > 0 ? TabWidth : 2;
            e.UseSpacesForTab = UseSpacesForTab;
        }
    }
}
