using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>「毎回変わる文字 → 使うときに聞く名前」の 1 行。</summary>
public sealed partial class TemplateReplacementViewModel(Action<TemplateReplacementViewModel> changed) : ObservableObject
{
    [ObservableProperty] private string _from = "";
    [ObservableProperty] private string _field = "";

    /// <summary>この行の直すところ（見つからない・名前が無い）。無ければ空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    private string _problem = "";

    /// <summary>何も書いていない行には消すボタンを出さない（末尾の空き行）。</summary>
    [ObservableProperty] private bool _canRemove;

    public bool HasProblem => Problem.Length > 0;
    public bool IsBlank => From.Length == 0 && Field.Trim().Length == 0;

    partial void OnFromChanged(string value) => changed(this);
    partial void OnFieldChanged(string value) => changed(this);
}

/// <summary>保存されるファイルの 1 行（名前は欄に変えたあとの形）。</summary>
public sealed partial class TemplatePreviewFile(TemplateSourceFile source) : ObservableObject
{
    public TemplateSourceFile Source { get; } = source;
    [ObservableProperty] private string _name = source.RelativePath;

    public override string ToString() => Name;
}

/// <summary>「テンプレートとして保存」の窓（§3）：名前・毎回変わる文字・保存されるファイルと中身。</summary>
public sealed partial class SaveTemplateDialogViewModel : ObservableObject
{
    private readonly IReadOnlyList<TemplateSourceFile> _sources;
    private readonly string? _root;

    /// <param name="root">保存先（テスト・描画ハーネス用。普段は自分のテンプレートのフォルダー）。</param>
    public SaveTemplateDialogViewModel(IReadOnlyList<TemplateSourceFile> sources, string initialTitle, string? root = null)
    {
        _sources = sources;
        _root = root;
        _title = initialTitle;
        Files = sources.Select(source => new TemplatePreviewFile(source)).ToList();
        _selectedFile = Files.FirstOrDefault();
        AddBlankRow();
        Update();
    }

    public ObservableCollection<TemplateReplacementViewModel> Replacements { get; } = [];
    public IReadOnlyList<TemplatePreviewFile> Files { get; }

    [ObservableProperty] private string _title;
    [ObservableProperty] private TemplatePreviewFile? _selectedFile;
    [ObservableProperty] private string _previewContent = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorText = "";

    public bool HasError => ErrorText.Length > 0;

    /// <summary>できたテンプレートの名前（保存したあとだけ）。</summary>
    public string? SavedTitle { get; private set; }

    public event EventHandler? Completed;

    /// <summary>1 つだけ選んだときの初めの名前（ファイルなら拡張子を除く）。複数なら人に決めてもらう。</summary>
    public static string SuggestTitle(IReadOnlyList<string> paths)
        => paths.Count != 1 ? ""
            : Directory.Exists(paths[0]) ? Path.GetFileName(Path.TrimEndingDirectorySeparator(paths[0]))
            : Path.GetFileNameWithoutExtension(paths[0]);

    partial void OnTitleChanged(string value) => ShowTitleError();

    // 打っている途中で「入力してください」とは言わない。もうある名前だけすぐ知らせる。
    private void ShowTitleError()
        => ErrorText = Title.Trim() is { Length: > 0 } title ? TemplateMaker.TitleError(title, _root) ?? "" : "";

    partial void OnSelectedFileChanged(TemplatePreviewFile? value) => UpdateContent();

    [RelayCommand]
    private void Remove(TemplateReplacementViewModel row)
    {
        Replacements.Remove(row);
        if (Replacements.Count == 0 || !Replacements[^1].IsBlank)
            AddBlankRow();
        Update();
    }

    [RelayCommand]
    private void Save()
    {
        if (TemplateMaker.TitleError(Title.Trim(), _root) is { } titleError)
        {
            ErrorText = titleError;
            return;
        }
        if (Replacements.FirstOrDefault(row => row.HasProblem || (!row.IsBlank && !IsComplete(row))) is { } bad)
        {
            ErrorText = bad.HasProblem
                ? $"「毎回変わる文字」を直してください：{bad.Problem}"
                : $"「{(bad.From.Length > 0 ? bad.From : bad.Field)}」の行が書きかけです。両方の欄を埋めるか、行を消してください。";
            return;
        }
        try
        {
            TemplateMaker.Save(Title, _sources, Current(), _root);
        }
        catch (InvalidOperationException ex)
        {
            ErrorText = ex.Message;
            return;
        }
        SavedTitle = Title.Trim();
        Completed?.Invoke(this, EventArgs.Empty);
    }

    private void AddBlankRow() => Replacements.Add(new TemplateReplacementViewModel(OnRowChanged));

    private void OnRowChanged(TemplateReplacementViewModel row)
    {
        // 最後の行に書き始めたら、次の空き行を足す。
        if (!row.IsBlank && ReferenceEquals(row, Replacements[^1]))
            AddBlankRow();
        Update();
    }

    private static bool IsComplete(TemplateReplacementViewModel row)
        => row.From.Length > 0 && FolderTemplates.IsValidFieldName(row.Field.Trim());

    private IReadOnlyList<TemplateReplacement> Current()
        => Replacements.Where(row => IsComplete(row) && !row.HasProblem)
            .Select(row => new TemplateReplacement(row.From, row.Field.Trim())).ToList();

    private void Update()
    {
        ShowTitleError();
        for (var i = 0; i < Replacements.Count; i++)
        {
            var row = Replacements[i];
            row.CanRemove = !row.IsBlank;
            row.Problem = TemplateMaker.RowProblem(row.From, row.Field.Trim(), Replacements.Take(i).Select(other => other.From), _sources);
        }
        var current = Current();
        foreach (var file in Files)
            file.Name = TemplateMaker.Apply(file.Source.RelativePath, current);
        UpdateContent();
    }

    private void UpdateContent()
        => PreviewContent = SelectedFile is { } file ? TemplateMaker.Preview(file.Source, Current()) : "";
}
