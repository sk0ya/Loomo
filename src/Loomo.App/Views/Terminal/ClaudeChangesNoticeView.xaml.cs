using System.Windows.Controls;

namespace sk0ya.Loomo.App.Views;

/// <summary>ターミナルの右上に重ねる「Claude が変更しました」の札（§15.4）。中身は <see cref="ViewModels.ClaudeChangesNoticeViewModel"/>。</summary>
public partial class ClaudeChangesNoticeView : UserControl
{
    public ClaudeChangesNoticeView() => InitializeComponent();
}
