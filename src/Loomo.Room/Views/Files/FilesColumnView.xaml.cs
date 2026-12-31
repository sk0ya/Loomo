using System.Collections.Specialized;

using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Services.Infrastructure;

namespace sk0ya.Loomo.App.Views;

/// <summary>ファイル一覧の1カラム。詳細リスト・並べ替え・絞り込み・複数選択・
/// ドラッグ＆ドロップ・右クリックを担う。
///
/// <para>操作の語彙（右クリックの項目名と並び、Ctrl+C/X/V/D・F2・Delete）はサイドバーのツリー
/// （<see cref="FolderTreeView"/>）と揃える——同じ操作が2箇所で違う名前・違う順に並ぶ方が事故になる。
/// 実体は ViewModel 経由で同じ <see cref="FolderTreeCommandHandler"/> に落ちる。</para></summary>
public partial class FilesColumnView : UserControl
{
    private FilesColumnViewModel? _boundVm;
    private readonly FilesColumnWidthPresenter _columnWidths;
    private readonly FilesColumnBreadcrumbPickerPresenter _breadcrumbPicker;
    private double _placesPaneWidth = 240;
    private readonly FileCommands _fileCommands;
    private readonly FilesColumnKeyboardInteractionController _keyboardInteraction;

    public FilesColumnView()
    {
        InitializeComponent();
        // 作ったものは ViewModel の PendingSelection が選ぶので、ここで改めて示すものは無い。
        _fileCommands = new FileCommands(this, NewFileDialog.FileDialogs, reveal: _ => { });
        _keyboardInteraction = new FilesColumnKeyboardInteractionController(EntryList, FilterBox, () => Vm, _fileCommands);
        MenuRow.Attach(EntryList, MenuRows);
        EntryList.ContextMenu!.SetResourceReference(StyleProperty, "FileContextMenu");
        ItemsFileDragSource.Attach(EntryList, row => row is FileEntryViewModel entry ? [entry.FullPath] : [],
            DragDropEffects.Copy | DragDropEffects.Move);
        FileDropTarget.Attach(EntryList, _fileCommands);
        _columnWidths = new FilesColumnWidthPresenter(EntryList, this);
        _breadcrumbPicker = new FilesColumnBreadcrumbPickerPresenter(
            BreadcrumbPickerPopup, BreadcrumbPickerTree, BreadcrumbScroll, () => Vm);
        DataContextChanged += OnDataContextChanged;
        // 閉じたカラムの裏で ZIP 生成を走らせ続けない
        // （ZIP は途中の一時ファイルもコマンド側が片付ける）。
        Unloaded += (_, _) =>
        {
            _keyboardInteraction.StopTypeAheadTimer();
            _fileCommands.CancelPending();
            // 住所欄を開いたまま外されたら、畳んでウィンドウの見張りも外す（見張りが残ると
            // 閉じたカラムがウィンドウのクリックを掴み続ける）。
            Vm?.CancelAddressEdit();
            UpdateAddressSuggestionPopup();
        };
        // クリック・フォーカスのどちらでも「操作対象のカラム」になる。
        PreviewMouseDown += (_, _) => Vm?.NotifyActivated();
        PreviewGotKeyboardFocus += (_, _) => Vm?.NotifyActivated();
        // Ctrl+L はペイン全体で受ける（一覧・絞り込み欄、どこにフォーカスがあっても住所へ飛べる）。
        PreviewKeyDown += OnColumnPreviewKeyDown;
    }

    private FilesColumnViewModel? Vm => DataContext as FilesColumnViewModel;

    private void OnColumnGripMouseDown(object sender, MouseButtonEventArgs e)
        => _columnWidths.OnColumnGripMouseDown(sender, e);

    private void OnColumnGripDragStarted(object sender, DragStartedEventArgs e)
        => _columnWidths.OnColumnGripDragStarted(sender, e);

    private void OnColumnGripDragDelta(object sender, DragDeltaEventArgs e)
        => _columnWidths.OnColumnGripDragDelta(sender, e);

    private void OnColumnGripDragCompleted(object sender, DragCompletedEventArgs e)
        => _columnWidths.OnColumnGripDragCompleted(sender, e);

    /// <summary>このカラムへフォーカスを移す（ペインのフォーカス受け口から呼ばれる）。</summary>
    public void FocusList()
        => _keyboardInteraction.FocusList();

    /// <summary>押すとボタンは消えるので、焦点を一覧へ移す。</summary>
    private void OnReturnToWorkspace(object sender, RoutedEventArgs e)
        => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, FocusList);

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_boundVm is not null)
            _boundVm.PropertyChanged -= OnVmPropertyChanged;
        _boundVm = Vm;
        _columnWidths.Attach(_boundVm);
        if (_boundVm is not null)
            _boundVm.PropertyChanged += OnVmPropertyChanged;
    }

    // VM が「この行を選んでほしい」と言ってきたら（作成・名前変更・貼り付けの直後、Reveal）、
    // 一覧の中から探して選択＋スクロールする。行の実体化はレイアウト後なので一度譲る。
    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 候補は入力のたびに作り直されるので、その結果に合わせてポップアップを開閉する
        // （OnAddressTextChanged が先に走るため、ここでは新しい候補が見えている）。
        if (e.PropertyName is nameof(FilesColumnViewModel.AddressText)
            or nameof(FilesColumnViewModel.AddressError)
            or nameof(FilesColumnViewModel.IsAddressEditing))
        {
            UpdateAddressSuggestionPopup();
            return;
        }

        // 一覧の形が変わると列見出しの出入りも変わる。自動のあいだは出した時点で配り直す。
        if (e.PropertyName == nameof(FilesColumnViewModel.DisplayMode))
        {
            _columnWidths.OnDisplayModeChanged();
            return;
        }

        if (e.PropertyName == nameof(FilesColumnViewModel.CurrentFolder))
        {
            _columnWidths.OnFolderChanged();
            return;
        }

        if (e.PropertyName != nameof(FilesColumnViewModel.PendingSelection) || Vm?.PendingSelection is not { } path)
            return;
        Vm.PendingSelection = null;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => SelectPath(path)));
    }

    private void SelectPath(string fullPath)
    {
        if (Vm is null)
            return;
        var target = Vm.Entries.FirstOrDefault(
            entry => FilePathRelations.AreEqual(entry.FullPath, fullPath));
        if (target is null)
            return;
        EntryList.SelectedItems.Clear();
        EntryList.SelectedItem = target;
        EntryList.ScrollIntoView(target);
    }

    // ===== 場所（ワークスペース・ピン留め・クイックアクセス・PC） =====

    private void OnPlacesExpanded(object sender, RoutedEventArgs e)
    {
        if (PlacesColumn.Width.Value < 1)
            PlacesColumn.Width = new GridLength(Math.Clamp(_placesPaneWidth, 180, 420));
        PlacesSplitter.Visibility = Visibility.Visible;
        Vm?.SetPlacesOpen(true);
    }

    private void OnPlacesCollapsed(object sender, RoutedEventArgs e)
    {
        if (PlacesColumn.ActualWidth >= 1)
            _placesPaneWidth = Math.Clamp(PlacesColumn.ActualWidth, 180, 420);
        PlacesSplitter.Visibility = Visibility.Collapsed;
        PlacesColumn.Width = new GridLength(0);
        Vm?.SetPlacesOpen(false);
    }

    private void OnBreadcrumbPickerMouseDown(object sender, MouseButtonEventArgs e)
        => _breadcrumbPicker.OnPickerMouseDown();

    private void OnBreadcrumbPickerMouseUp(object sender, MouseButtonEventArgs e)
        => _breadcrumbPicker.OnPickerMouseUp(e);

    private void OnBreadcrumbScrollChanged(object sender, ScrollChangedEventArgs e)
        => _breadcrumbPicker.OnBreadcrumbScrollChanged(e);

    private void OnBreadcrumbPickerClick(object sender, RoutedEventArgs e)
        => _breadcrumbPicker.OnPickerClick(sender, e);

    private void OnBreadcrumbPickerItemExpanded(object sender, RoutedEventArgs e)
        => _breadcrumbPicker.OnItemExpanded(sender, e);

    private void OnBreadcrumbPickerPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        => _breadcrumbPicker.OnPreviewMouseLeftButtonDown(sender, e);

    /// <summary>場所は常設の縦パネルであってポップアップではないので、項目を開いても畳まない。
    /// 閉じるのはツールバーの「場所」ボタンを押したときだけにする（続けて別の場所へ飛べる）。</summary>
    private void OnPlaceClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: FilesPlace place })
            Vm?.OpenPlace(place);
    }

    // ===== 選択・起動 =====

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is not null && EntryList.SelectedItems.Count == 1
            && EntryList.SelectedItem is FileEntryViewModel entry)
            Vm.NotifySelected(entry.FullPath);
    }

    private void OnListMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EntryAt(e.OriginalSource) is { } entry)
        {
            Vm?.OpenEntry(entry);
            e.Handled = true;
        }
    }

    private void OnListPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 右クリックした行を操作対象にする。選択集合の中を右クリックしたときは集合を保つ
        // （一括操作の対象にするため）。集合の外ならその1件へ絞る（エクスプローラーと同じ）。
        if (EntryAt(e.OriginalSource) is not { } entry)
            return;
        if (!EntryList.SelectedItems.Contains(entry))
        {
            EntryList.SelectedItems.Clear();
            EntryList.SelectedItem = entry;
        }
    }

    private void OnListPreviewKeyDown(object sender, KeyEventArgs e)
        => _keyboardInteraction.OnListPreviewKeyDown(e);

    // 一覧への直接の文字入力は Explorer と同じ type-ahead 選択にする。j/k は上の KeyDown で
    // 移動として処理済みなので、ここには通常の文字入力だけが届く。
    private void OnListPreviewTextInput(object sender, TextCompositionEventArgs e)
        => _keyboardInteraction.OnPreviewTextInput(e);

    // ===== コンテキストメニュー =====

    private IEnumerable<MenuRow?> MenuRows()
    {
        if (Vm is not { } vm)
            return [];
        var selection = EntryList.SelectedItems.OfType<FileEntryViewModel>().ToList();
        var single = selection is [var only] ? only : null;
        return new FileMenu(vm, _fileCommands, single, selection).ListRows(vm, single);
    }

    private static FileEntryViewModel? EntryAt(object? source)
        => ItemsFileDragSource.RowOf(source as DependencyObject)?.DataContext as FileEntryViewModel;

    // ===== 絞り込み（「/」で開く下端のバー） =====

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
        => _keyboardInteraction.OnFilterKeyDown(e);
}
