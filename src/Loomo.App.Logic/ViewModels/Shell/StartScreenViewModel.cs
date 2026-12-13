using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>初めて起動したときにエディタ欄へ重ねる開始画面。部屋（ワークスペース）がまだ一つも無く、
/// エディタに空の無題タブしか無いあいだだけ見える。
/// <para>タブは消さずに上へ重ねる——エディタは「最後のタブを閉じたら無題タブを足す」作りで、タブ 0 枚を想定していない。
/// フォルダーを開く・別のタブを開く・無題タブに書き始める（「空のファイルに書く」）のどれかで消え、その起動中は戻らない。</para></summary>
public sealed partial class StartScreenViewModel : ObservableObject
{
    private readonly WorkspaceListViewModel _workspaces;
    private readonly TabsViewModel _tabs;
    private bool _dismissed;

    public StartScreenViewModel(WorkspaceListViewModel workspaces, TabsViewModel tabs)
    {
        _workspaces = workspaces;
        _tabs = tabs;
        _workspaces.PropertyChanged += OnWorkspacesChanged;
        _workspaces.Workspaces.CollectionChanged += (_, _) => Refresh();
        _tabs.EditorTabs.CollectionChanged += OnEditorTabsChanged;
        foreach (var tab in _tabs.EditorTabs)
            tab.PropertyChanged += OnEditorTabChanged;
        Refresh();
    }

    [ObservableProperty]
    private bool _isVisible;

    /// <summary>「空のファイルに書く」：開始画面をしまい、下の無題タブへ入力を渡す（焦点は受け手が移す）。</summary>
    public event EventHandler? WriteRequested;

    [RelayCommand]
    private void OpenFolder() => _workspaces.OpenFolderCommand.Execute(null);

    [RelayCommand]
    private void Write()
    {
        _dismissed = true;
        Refresh();
        WriteRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>見えるか：部屋が無い・しまわれていない・エディタのタブが空の無題 1 枚だけ。</summary>
    public static bool ShouldShow(bool hasWorkspace, bool dismissed, IReadOnlyList<TabEntryViewModel> editorTabs)
        => !hasWorkspace && !dismissed
           && editorTabs.Count <= 1
           && editorTabs.All(t => t.FilePath is null && !t.IsModified && t.Title == "Untitled");

    private void Refresh()
    {
        // 保存のある部屋を読んだ直後は ActiveEntry がまだ立っていないことがあるので、一覧の件数でも見る。
        var hasWorkspace = _workspaces.ActiveEntry is not null || _workspaces.Workspaces.Count > 0;
        var show = ShouldShow(hasWorkspace, _dismissed, _tabs.EditorTabs);
        // 一度消えたら戻さない（フォルダーを開いたあとに部屋を消す等で条件が戻っても、もう初めての人ではない）。
        if (IsVisible && !show)
            _dismissed = true;
        IsVisible = show;
    }

    private void OnWorkspacesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkspaceListViewModel.ActiveEntry))
            Refresh();
    }

    private void OnEditorTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (TabEntryViewModel tab in e.OldItems)
                tab.PropertyChanged -= OnEditorTabChanged;
        if (e.NewItems is not null)
            foreach (TabEntryViewModel tab in e.NewItems)
                tab.PropertyChanged += OnEditorTabChanged;
        Refresh();
    }

    private void OnEditorTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TabEntryViewModel.Title) or nameof(TabEntryViewModel.IsModified)
            or nameof(TabEntryViewModel.FilePath))
            Refresh();
    }
}
