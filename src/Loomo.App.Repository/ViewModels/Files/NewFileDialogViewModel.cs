using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>新規ファイルの窓の頼み方。<see cref="FixedTemplateId"/> があれば一覧を出さず名前だけ聞く
/// （右クリック「新規作成 ▸ C# クラス…」から）。</summary>
public sealed record NewFileDialogRequest(
    NewFileLocation Location,
    string DisplayDirectory,
    Func<NewFileTemplate, string, CancellationToken, Task<NewFileCreation>> Create,
    string? FixedTemplateId = null)
{
    /// <summary>自分のテンプレートの「編集」で、そのファイルをエディタに開く。null なら編集を出さない。</summary>
    public Action<string>? OpenFile { get; init; }
}

/// <summary>テンプレートが聞く欄の 1 つ（「年月」）。</summary>
public sealed partial class TemplateFieldViewModel(string name, string value, Action<TemplateFieldViewModel> changed) : ObservableObject
{
    public string Name { get; } = name;
    [ObservableProperty] private string _value = value;
    partial void OnValueChanged(string value) => changed(this);
}

/// <summary>新規ファイルの窓。名前・テンプレートの一覧（同梱・自分の・dotnet new・Rider・Visual Studio）・
/// 作られるパスと中身のプレビュー。dotnet new・VS・Rider の一覧は裏で読み、読めたものから足す。</summary>
public sealed partial class NewFileDialogViewModel : ObservableObject
{
    private readonly NewFileDialogRequest _request;
    private readonly string? _userTemplates;
    private readonly ObservableCollection<NewFileTemplate> _templates = [];
    private readonly Dictionary<NewFileTemplateSource, IReadOnlyList<NewFileTemplate>> _bySource = [];
    private readonly Dictionary<string, string> _fieldValues = new(StringComparer.Ordinal);
    private CancellationTokenSource? _creating;

    /// <param name="userTemplates">自分のテンプレートの置き場所（テスト・描画ハーネス用。普段は null）。</param>
    public NewFileDialogViewModel(NewFileDialogRequest request, string? userTemplates = null)
    {
        _userTemplates = userTemplates;
        _request = request;
        TemplatesView = CollectionViewSource.GetDefaultView(_templates);
        TemplatesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(NewFileTemplate.Group)));
        TemplatesView.Filter = item => item is NewFileTemplate template && Matches(template, Filter);

        _bySource[NewFileTemplateSource.Builtin] = LoomoFileTemplates.Builtin;
        _bySource[NewFileTemplateSource.User] = LoomoFileTemplates.LoadUser(_userTemplates);
        // 前に読んだ dotnet new・VS の一覧はすぐ出す（読み直しは開いたあと裏で）。
        if (DotnetNewTemplates.Cached() is { } cached)
            _bySource[NewFileTemplateSource.DotnetNew] = cached;
        if (VisualStudioItemTemplates.Cached() is { } visualStudio)
            _bySource[NewFileTemplateSource.VisualStudio] = visualStudio;
        Rebuild();

        var preferred = request.FixedTemplateId
            ?? request.Location.Project?.Language switch
            {
                "C#" => LoomoFileTemplates.CSharpClassId,
                "F#" => LoomoFileTemplates.FSharpModuleId,
                _ => LoomoFileTemplates.MarkdownId,
            };
        SelectedTemplate = _templates.FirstOrDefault(template => template.Id == preferred) ?? _templates.FirstOrDefault();
        IsCompact = request.FixedTemplateId is not null && SelectedTemplate?.Id == request.FixedTemplateId;
    }

    public ICollectionView TemplatesView { get; }

    /// <summary>一覧を出さず名前だけ聞く形か。</summary>
    public bool IsCompact { get; }

    /// <summary>窓の見出し（「新規ファイル — Models\」「C# クラス — Models\」）。</summary>
    public string Caption => (IsCompact && SelectedTemplate is { } template ? QuickTitle(template) : "新規ファイル")
        + " — " + _request.DisplayDirectory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate))]
    private string _name = "";

    [ObservableProperty]
    private string _filter = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameLabel), nameof(NameHint), nameof(CanCreate), nameof(Caption), nameof(ShowName))]
    private NewFileTemplate? _selectedTemplate;

    /// <summary>作られるファイル（複数なら 1 行 1 件）。</summary>
    [ObservableProperty] private string _previewPaths = "";

    /// <summary>中身の先頭。</summary>
    [ObservableProperty] private string _previewContent = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(CanCreate))]
    private string _errorText = "";

    /// <summary>裏で読んでいる一覧の進み具合（「dotnet new の一覧を読み込み中…」）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string _statusText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreate), nameof(CreateLabel))]
    private bool _isBusy;

    public bool HasError => ErrorText.Length > 0;
    public bool HasStatus => StatusText.Length > 0;

    public string NameLabel => SelectedTemplate switch
    {
        { NeedsName: false } => "名前（このテンプレートは名前が決まっています）",
        { Language: "C#" or "F#" or "VB" } => "名前（型の名前・ファイル名）",
        _ => "名前",
    };

    /// <summary>名前の欄を出すか。フォルダーのテンプレートは名前でなく、自分の欄（<see cref="Fields"/>）を聞く。</summary>
    public bool ShowName => SelectedTemplate is not { Source: NewFileTemplateSource.User, NeedsName: false };

    /// <summary>選んだテンプレートが聞く欄。打った値は、テンプレートを選び直しても同じ名前の欄に残す。</summary>
    public ObservableCollection<TemplateFieldViewModel> Fields { get; } = [];

    private string TypedName => ShowName ? Name.Trim() : "";

    private NewFileTemplate Filled(NewFileTemplate template)
        => template.Fields.Count == 0
            ? template
            : template.Fill(Fields.ToDictionary(field => field.Name, field => field.Value.Trim()));

    private void OnFieldChanged(TemplateFieldViewModel field)
    {
        _fieldValues[field.Name] = field.Value;
        UpdatePreview();
    }

    public string NameHint => SelectedTemplate?.Description ?? "";

    public bool CanCreate => !IsBusy && SelectedTemplate is not null && !HasError
        && (SelectedTemplate.NeedsName ? Name.Trim().Length > 0 : true);

    public string CreateLabel => IsBusy ? "作成中…" : "作成";

    /// <summary>作れたもの（窓を閉じたあと呼び出し側が開く・選ぶ）。</summary>
    public NewFileCreation? Result { get; private set; }

    /// <summary>作り終えた（窓を閉じる合図）。</summary>
    public event EventHandler? Completed;

    /// <summary>右クリックの「新規作成 ▸」に出す名前（「C# クラス」「F# モジュール」）。</summary>
    public static string QuickTitle(NewFileTemplate template)
        => template.Language is { } language && template.Group == language ? $"{language} {template.Title}" : template.Title;

    partial void OnNameChanged(string value) => UpdatePreview();

    partial void OnSelectedTemplateChanged(NewFileTemplate? value)
    {
        IReadOnlyList<string> names = value?.Fields ?? [];
        if (!names.SequenceEqual(Fields.Select(field => field.Name)))
        {
            Fields.Clear();
            foreach (var name in names)
                Fields.Add(new TemplateFieldViewModel(name, _fieldValues.GetValueOrDefault(name, ""), OnFieldChanged));
        }
        UpdatePreview();
    }

    /// <summary>「編集」で開けるファイル（フォルダーのテンプレートなら中のファイル全部）。自分のテンプレートでなければ空。</summary>
    public static IReadOnlyList<string> EditableFiles(NewFileTemplate template)
    {
        if (template.UserPath is not { } path)
            return [];
        try
        {
            return Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .OrderBy(file => file, StringComparer.CurrentCultureIgnoreCase).ToList()
                : File.Exists(path) ? [path] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public Action<string>? OpenFile => _request.OpenFile;

    /// <summary>自分のテンプレートをゴミ箱へ送り、一覧を読み直す（確かめるのは窓の側）。</summary>
    public void DeleteUserTemplate(NewFileTemplate template)
    {
        if (template.UserPath is not { } path)
            return;
        try
        {
            FolderTreeCommandHandler.SendToRecycleBin(path, Directory.Exists(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException)
        {
            ErrorText = $"削除できませんでした: {ex.Message}";
            return;
        }
        SetTemplates(NewFileTemplateSource.User, LoomoFileTemplates.LoadUser(_userTemplates));
        if (SelectedTemplate is null || !_templates.Contains(SelectedTemplate))
            SelectedTemplate = TemplatesView.Cast<NewFileTemplate>().FirstOrDefault();
    }

    /// <summary>絞り込みで何も残っていないときの説明（一覧の中に出す）。</summary>
    public string NoMatchText => TemplatesView.IsEmpty && Filter.Trim().Length > 0
        ? $"「{Filter.Trim()}」に合うテンプレートはありません。"
        : "";

    public bool HasNoMatch => NoMatchText.Length > 0;

    partial void OnFilterChanged(string value)
    {
        TemplatesView.Refresh();
        OnPropertyChanged(nameof(NoMatchText));
        OnPropertyChanged(nameof(HasNoMatch));
        // 絞り込みで選択が見えなくなったら、見えている先頭へ。
        if (SelectedTemplate is null || !Matches(SelectedTemplate, value))
            SelectedTemplate = TemplatesView.Cast<NewFileTemplate>().FirstOrDefault();
    }

    /// <summary>名前の欄で ↑↓ を押したとき、一覧の選択を動かす（手を名前の欄から離さずに選べる）。</summary>
    public void MoveSelection(int delta)
    {
        var visible = TemplatesView.Cast<NewFileTemplate>().ToList();
        if (visible.Count == 0)
            return;
        var index = SelectedTemplate is null ? -1 : visible.IndexOf(SelectedTemplate);
        SelectedTemplate = visible[Math.Clamp(index + delta, 0, visible.Count - 1)];
    }

    /// <summary>dotnet new・Rider・Visual Studio の一覧を裏で読む（窓を開いたあと 1 回）。</summary>
    public async Task LoadMoreAsync()
    {
        if (IsCompact)
            return;
        var pending = new List<string>();
        void ShowPending() => StatusText = pending.Count == 0 ? "" : string.Join("・", pending) + " を読み込み中…";
        var failures = new List<string>();

        async Task Load(string label, NewFileTemplateSource source, Func<Task<(IReadOnlyList<NewFileTemplate>, string?)>> load)
        {
            pending.Add(label);
            ShowPending();
            try
            {
                var (templates, error) = await load();
                if (error is not null)
                    failures.Add(error);
                if (templates.Count > 0 || !_bySource.ContainsKey(source))
                    SetTemplates(source, templates);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                failures.Add($"{label}を読めませんでした: {ex.Message}");
            }
            finally
            {
                pending.Remove(label);
                ShowPending();
                if (pending.Count == 0 && failures.Count > 0)
                    StatusText = string.Join(" ", failures);
            }
        }

        var directory = _request.Location.Directory;
        await Task.WhenAll(
            Load("Visual Studio のテンプレート", NewFileTemplateSource.VisualStudio,
                async () => ((await VisualStudioItemTemplates.RefreshAsync()), null)),
            Load("Rider のテンプレート", NewFileTemplateSource.Rider,
                async () => ((await Task.Run(() => RiderFileTemplates.Load(RiderFileTemplates.SolutionSettingsFiles(directory)))), null)),
            Load("dotnet new の一覧", NewFileTemplateSource.DotnetNew,
                async () =>
                {
                    var list = await DotnetNewTemplates.RefreshAsync();
                    return (list.Templates, list.Error);
                }));
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (!CanCreate || SelectedTemplate is not { } template)
            return;
        if (Fields.FirstOrDefault(field => field.Value.Trim().Length == 0) is { } empty)
        {
            ErrorText = $"「{empty.Name}」を入力してください。";
            return;
        }
        IsBusy = true;
        ErrorText = "";
        if (template.IsDotnetNew)
            StatusText = $"dotnet new {template.DotnetShortName} で作っています（プロジェクトの評価に数秒〜数十秒かかることがあります。キャンセルで止められます）…";
        _creating = new CancellationTokenSource();
        try
        {
            Result = await _request.Create(Filled(template), TypedName, _creating.Token);
            StatusText = "";
            Completed?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            StatusText = "作成をやめました。";
        }
        catch (InvalidOperationException ex)
        {
            StatusText = "";
            ErrorText = ex.Message;
        }
        finally
        {
            IsBusy = false;
            _creating.Dispose();
            _creating = null;
        }
    }

    /// <summary>作成中なら止める（true を返したら窓は閉じない）。</summary>
    public bool CancelRunning()
    {
        if (_creating is null)
            return false;
        _creating.Cancel();
        return true;
    }

    [RelayCommand]
    private static void OpenTemplatesFolder()
    {
        try
        {
            FileExplorerLauncher.OpenInExplorer(LoomoFileTemplates.EnsureUserTemplatesDirectory());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ToastService.Error($"テンプレートのフォルダーを開けませんでした: {ex.Message}");
        }
    }

    private void UpdatePreview()
    {
        ErrorText = "";
        if (SelectedTemplate is not { } template)
        {
            PreviewPaths = "";
            PreviewContent = "";
            return;
        }
        var typed = TypedName;
        template = Filled(template);
        if (template.IsDotnetNew)
        {
            var name = NewFileTemplatePlanner.ValuesFor(template, typed, _request.Location).Name;
            PreviewPaths = $"dotnet new {template.DotnetShortName}"
                + (template.NeedsName && name.Length > 0 ? $" -n {name}" : "")
                + $" -o {_request.DisplayDirectory}";
            PreviewContent = "中身とファイル名は dotnet new が決めます。";
            return;
        }
        if (template.NeedsName && typed.Length == 0)
        {
            // 名前が無いうちは、形が分かるよう仮の名前で見せる。
            var sample = NewFileTemplatePlanner.Plan(template, "Name", _request.Location, out _);
            PreviewPaths = string.Join(Environment.NewLine, sample.Select(file => "例: " + Display(file.FullPath)));
            PreviewContent = Head(sample.FirstOrDefault()?.Content);
            return;
        }
        var planned = NewFileTemplatePlanner.Plan(template, typed, _request.Location, out var error);
        if (error is not null)
        {
            ErrorText = error;
            PreviewPaths = "";
            PreviewContent = "";
            return;
        }
        PreviewPaths = Paths(planned);
        PreviewContent = Contents(planned);
        var existing = NewFileTemplatePlanner.Existing(planned);
        if (existing.Count > 0)
            ErrorText = $"{string.Join("、", existing.Select(Path.GetFileName))} はもうあります。別の名前にしてください。";
    }

    private string Display(string fullPath)
    {
        var relative = Path.GetRelativePath(_request.Location.Directory, fullPath);
        // 作成先の見え方（ワークスペースからの表示は / 区切り）に区切りを揃える。
        const char Back = '\\';
        var separator = _request.DisplayDirectory.Contains('/') && !_request.DisplayDirectory.Contains(Back) ? '/' : Back;
        return _request.DisplayDirectory.TrimEnd('/', Back) + separator
            + relative.Replace(Back, separator).Replace('/', separator);
    }

    private string Paths(IReadOnlyList<PlannedFile> planned)
    {
        const int Shown = 10;
        return string.Join(Environment.NewLine, planned.Take(Shown).Select(file => Display(file.FullPath)))
            + (planned.Count > Shown ? $"{Environment.NewLine}…ほか {planned.Count - Shown} 個" : "");
    }

    /// <summary>1 つならその中身、いくつかあるならファイル名を頭に付けて並べる。</summary>
    private static string Contents(IReadOnlyList<PlannedFile> planned)
        => planned.Count <= 1
            ? Head(planned.FirstOrDefault()?.Content)
            : string.Join(Environment.NewLine + Environment.NewLine, planned.Take(10)
                .Select(file => $"── {Path.GetFileName(file.FullPath)} ──{Environment.NewLine}{Head(file.Content)}"));

    private static string Head(string? content)
    {
        if (string.IsNullOrEmpty(content))
            return "（空のファイル）";
        var lines = content.Replace("\r", "").Split('\n');
        return string.Join(Environment.NewLine, lines.Take(40)) + (lines.Length > 40 ? Environment.NewLine + "…" : "");
    }

    internal void SetTemplates(NewFileTemplateSource source, IReadOnlyList<NewFileTemplate> templates)
    {
        _bySource[source] = templates;
        Rebuild();
    }

    /// <summary>一覧を作り直す。並びは「その場所の言語に合うもの → ファイル → 自分の → dotnet new → Rider → VS」。
    /// 選択は Id で保つ。変わった分だけ差し替える：全部を入れ直すと選択がいったん外れ、入力中の欄まで作り直されて
    /// 焦点が飛ぶ（窓を開いて数秒は、裏の一覧が読めるたびにここへ来る）。</summary>
    private void Rebuild()
    {
        var selectedId = SelectedTemplate?.Id;
        var language = _request.Location.Project?.Language;
        int Rank(NewFileTemplate template)
        {
            var languageMatch = language is not null && template.Language == language;
            return (template.Source, languageMatch) switch
            {
                (NewFileTemplateSource.Builtin, true) => 0,
                (NewFileTemplateSource.Builtin, false) when template.Language is null => 1,
                (NewFileTemplateSource.User, _) => 2,
                (NewFileTemplateSource.DotnetNew, _) => 3,
                (NewFileTemplateSource.Rider, _) => 4,
                (NewFileTemplateSource.VisualStudio, true) => 5,
                (NewFileTemplateSource.Builtin, false) => 6, // ほかの言語の同梱分
                _ => 7,
            };
        }

        var ordered = _bySource.Values.SelectMany(list => list)
            .Select((template, index) => (template, index))
            .OrderBy(pair => Rank(pair.template))
            .ThenBy(pair => pair.template.Group, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.template)
            .ToList();
        var keep = ordered.ToHashSet();
        for (var i = _templates.Count - 1; i >= 0; i--)
            if (!keep.Contains(_templates[i]))
                _templates.RemoveAt(i);
        for (var i = 0; i < ordered.Count; i++)
        {
            if (i < _templates.Count && ReferenceEquals(_templates[i], ordered[i]))
                continue;
            var current = _templates.IndexOf(ordered[i]);
            if (current >= 0)
                _templates.Move(current, i);
            else
                _templates.Insert(i, ordered[i]);
        }
        if (selectedId is not null)
            SelectedTemplate = _templates.FirstOrDefault(template => template.Id == selectedId) ?? SelectedTemplate;
    }

    private static bool Matches(NewFileTemplate template, string filter)
    {
        var words = filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.All(word =>
            template.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || template.Group.Contains(word, StringComparison.CurrentCultureIgnoreCase)
            || (template.DotnetShortName?.Contains(word, StringComparison.OrdinalIgnoreCase) ?? false)
            || (template.Description?.Contains(word, StringComparison.CurrentCultureIgnoreCase) ?? false));
    }
}
