namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: タブの棚（§24.29・<see cref="TabShelfFeature"/>）を組み立てる。</summary>
public partial class ShellWindow {
    private TabShelfFeature? _tabShelf;
    private TabShelfFeature TabShelf => _tabShelf ??= new TabShelfFeature(_vm, EditWait, this, this, this, this, this);
}
