namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="WorkStartFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private WorkStartFeature? _workStartFeature;
    private WorkStartFeature WorkStart => _workStartFeature ??= new WorkStartFeature(WorktreeCreateDialog.Prompt, _tabs, _vm, _terminal, this, this, this, this);
}
