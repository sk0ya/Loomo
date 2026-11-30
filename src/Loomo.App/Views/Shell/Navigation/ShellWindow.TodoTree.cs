namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="TodoTreeFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private TodoTreeFeature? _todoTreeFeature;
    private TodoTreeFeature TodoTree => _todoTreeFeature ??= new TodoTreeFeature(SidebarTodoTree, () => SidebarTodoTree.FocusSelectedEntry(), _tabs, _vm, _workspace, this);
}
