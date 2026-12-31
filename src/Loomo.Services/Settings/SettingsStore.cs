using System;
using System.IO;
using System.Collections;
using System.Reflection;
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
/// 書く形は <see cref="LoomoSettings"/> そのもの（設定を足すときは <see cref="LoomoSettings"/> に 1 行足すだけ）。秘密は置かない。
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(), new PatternListConverter() }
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
            if (ExclusiveFile.Read(_filePath) is { } json && Read(JsonNode.Parse(json)) is { } saved)
                CopyInto(saved, settings);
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
        try { if (Read(JsonThreeWay.Merge(_known, mine, file)) is { } merged) CopyInto(merged, settings); }
        catch (JsonException) { return new HashSet<string>(); }   // 手で書き換えている途中など。次の変更で読み直す
        _known = file;
        return ToJson(settings).Where(item => !JsonNode.DeepEquals(item.Value, mine[item.Key])).Select(item => item.Key).ToHashSet();
    }

    /// <summary>画面の操作で設定を変えて保存する。保存に失敗しても、変えたことはこの起動中は効く。
    /// 設定や保存先を持たない相手（テスト・単体で出した画面）ではその分を飛ばす。</summary>
    public static void Change(SettingsStore? store, LoomoSettings? settings, Action<LoomoSettings>? change = null)
    {
        if (settings is null) return;
        change?.Invoke(settings);
        try { store?.Save(settings); }
        catch { /* 次の保存でまとめて書かれる */ }
    }

    /// <summary>保存して、画面に出す文を返す：保存できたら <paramref name="saved"/>、できなければその理由。</summary>
    public static string SaveMessage(SettingsStore? store, LoomoSettings settings, string saved)
    {
        try { store?.Save(settings); return saved; }
        catch (Exception ex) { return $"保存に失敗しました: {ex.Message}"; }
    }

    private static JsonObject ToJson(LoomoSettings settings)
        => (JsonObject)JsonSerializer.SerializeToNode(settings, JsonOpts)!;

    private static JsonObject? Parse(string? json)
    {
        try { return json is null ? null : JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }

    /// <summary>JSON を既定値の上に読む。書かれていない項目は既定のまま、使えない値は既定へ直す。</summary>
    private static LoomoSettings? Read(JsonNode? json)
    {
        if (json?.Deserialize<LoomoSettings>(JsonOpts) is not { } settings) return null;
        Repair(settings);
        return settings;
    }

    /// <summary>読んだ値を、いま使っている設定へ写す。設定のまとまり・一覧・表は DI の各所が参照を持っているので、
    /// 置き換えずに中身だけを入れ替える。null を許さない項目が null なら、いまの値を残す。</summary>
    private static void CopyInto(object source, object target)
    {
        var defaults = Activator.CreateInstance(source.GetType())!;
        foreach (var property in source.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanWrite) continue;
            var value = property.GetValue(source);
            var current = property.GetValue(target);
            if (value is null && property.GetValue(defaults) is not null) continue;
            if (value is IDictionary map && current is IDictionary currentMap)
            {
                currentMap.Clear();
                foreach (DictionaryEntry entry in map) currentMap[entry.Key] = entry.Value;
            }
            else if (value is IList list && current is IList currentList)
            {
                currentList.Clear();
                foreach (var item in list) currentList.Add(item);
            }
            else if (value is not null && current is not null && value.GetType().Namespace == typeof(LoomoSettings).Namespace && value.GetType().IsClass)
                CopyInto(value, current);
            else
                property.SetValue(target, value);
        }
    }

    /// <summary>手で書き換えて壊れた値・旧い版が書いた「未指定」（空・0）を直す。ID の解釈（知らない ID を捨てる等）は使う側が行う。</summary>
    private static void Repair(LoomoSettings s)
    {
        var defaults = new LoomoSettings();
        s.UserTheme = NullIfBlank(s.UserTheme);
        s.AccentColor = NullIfBlank(s.AccentColor);
        s.GitSessionMode = NullIfBlank(s.GitSessionMode) ?? defaults.GitSessionMode;
        s.BrowserTabSleepMinutes = Math.Max(0, s.BrowserTabSleepMinutes);
        s.BrowserScripts?.RemoveAll(b => b?.Id is not { } id || !id.StartsWith(BrowserScriptCommand.IdPrefix, StringComparison.Ordinal));

        if (s.Editor is { TabWidth: <= 0 } editor) editor.TabWidth = defaults.Editor.TabWidth;

        if (s.Appearance is { } look)
        {
            look.EditorTheme = NullIfBlank(look.EditorTheme) ?? defaults.Appearance.EditorTheme;
            look.MarkdownPreviewTheme = NullIfBlank(look.MarkdownPreviewTheme) ?? defaults.Appearance.MarkdownPreviewTheme;
            look.TerminalTheme = NullIfBlank(look.TerminalTheme) ?? defaults.Appearance.TerminalTheme;
            look.EditorFontFamily = NullIfBlank(look.EditorFontFamily);
            look.TerminalFontFamily = NullIfBlank(look.TerminalFontFamily);
            look.EditorFontSize = Math.Max(0, look.EditorFontSize);
            look.TerminalFontSize = Math.Max(0, look.TerminalFontSize);
            look.UiFontSize = Math.Max(0, look.UiFontSize);
            if (look.WingColumns <= 0) look.WingColumns = defaults.Appearance.WingColumns;
        }

        s.GitLogColumns?.Order?.RemoveAll(string.IsNullOrWhiteSpace);
        s.GitLogColumns?.Hidden?.RemoveAll(string.IsNullOrWhiteSpace);
        if (s.GitLayout is { } git)
        {
            git.BranchColumnWidth = Positive(git.BranchColumnWidth);
            git.CommitDetailRatio = git.CommitDetailRatio is > 0 and < 1 ? git.CommitDetailRatio : null;
            git.ReflogDetailWidth = Positive(git.ReflogDetailWidth);
            git.GraphWidth = Positive(git.GraphWidth);
            foreach (var (id, width) in git.LogColumnWidths?.ToList() ?? [])
                if (string.IsNullOrWhiteSpace(id) || width <= 0) git.LogColumnWidths!.Remove(id);
        }

        if (s.ActivityBar is { } bar)
        {
            bar.Primary = Trimmed(bar.Primary);
            bar.Secondary = Trimmed(bar.Secondary);
        }

        if (s.AzureDevOps is { } azure)
        {
            azure.OrganizationUrl = azure.OrganizationUrl?.Trim() ?? "";
            azure.Project = azure.Project?.Trim() ?? "";
            azure.PrTargets?.RemoveAll(t => string.IsNullOrWhiteSpace(t?.Project) || string.IsNullOrWhiteSpace(t.Repository));
            foreach (var target in azure.PrTargets ?? [])
                (target.Project, target.Repository) = (target.Project.Trim(), target.Repository.Trim());
        }

        if (s.Lsp is { } lsp)
        {
            lsp.DismissedPromptExtensions = Trimmed(lsp.DismissedPromptExtensions).ConvertAll(e => e.ToLowerInvariant());
            if (!Enum.IsDefined(lsp.UpdateReferencesOnFileMove)) lsp.UpdateReferencesOnFileMove = FileMoveReferenceUpdate.Prompt;
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    private static double? Positive(double? value) => value > 0 ? value : null;
    private static List<string> Trimmed(List<string>? ids)
        => (ids ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).ToList();

    /// <summary>まとめ表示のルール（並び順が優先順位）を、VS Code の <c>explorer.fileNesting.patterns</c> と同じ
    /// JSON オブジェクトで読み書きする。空オブジェクトは「何もまとめない」として尊重する。</summary>
    private sealed class PatternListConverter : JsonConverter<List<KeyValuePair<string, string>>>
    {
        public override List<KeyValuePair<string, string>> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
            => (JsonSerializer.Deserialize<Dictionary<string, string?>>(ref reader, options) ?? [])
                .Where(rule => !string.IsNullOrWhiteSpace(rule.Key) && !string.IsNullOrWhiteSpace(rule.Value))
                .Select(rule => new KeyValuePair<string, string>(rule.Key.Trim(), rule.Value!.Trim())).ToList();

        public override void Write(Utf8JsonWriter writer, List<KeyValuePair<string, string>> rules, JsonSerializerOptions options)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in rules)
                if (!string.IsNullOrWhiteSpace(key)) map[key] = value ?? "";
            JsonSerializer.Serialize(writer, map, options);
        }
    }
}
