namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 汎用タスクランナー（§31.17 <see cref="WorkspaceTasksFeature"/>）を組み立てる。</summary>
public partial class ShellWindow
{
    private WorkspaceTasksFeature? _tasks;
    private WorkspaceTasksFeature Tasks => _tasks ??= CreateTasks();

    private WorkspaceTasksFeature CreateTasks()
    {
        var feature = new WorkspaceTasksFeature(_terminal, _workspace, _vm, this, this, this, this, this, this);
        feature.StepFinished += step => TerminalSupport.RememberTaskOutputMatching(step);
        return feature;
    }
}
