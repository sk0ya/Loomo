namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 消えたファイル（§24.94）の配線。中身は <see cref="DeletedFilesFeature"/>。</summary>
public partial class ShellWindow
{
    private DeletedFilesFeature? _deletedFiles;

    private DeletedFilesFeature DeletedFiles => _deletedFiles ??= new DeletedFilesFeature(_git, _vm.GitSession, this, this, this);
}