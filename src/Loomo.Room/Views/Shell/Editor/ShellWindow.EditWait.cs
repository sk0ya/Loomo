namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ターミナルの EDITOR を部屋のエディタにする（§38.5）配線。中身は <see cref="EditWaitFeature"/>。</summary>
public partial class ShellWindow {
    private EditWaitFeature? _editWait;

    private EditWaitFeature EditWait => _editWait ??= new EditWaitFeature(this, this, Dispatcher);
}