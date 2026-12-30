using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace RoomBox;

/// <summary>確認用の部屋：打った字が届いたか・固まったとき・ポップアップ・ダイアログを見る。</summary>
internal sealed class DummyRoom : Window
{
    public DummyRoom(string name)
    {
        Title = $"部屋 {name}";
        Width = 700; Height = 450;
        FontSize = 15;
        var hash = name.Sum(c => c);
        Background = new SolidColorBrush(Color.FromRgb((byte)(30 + hash * 7 % 50), (byte)(40 + hash * 13 % 50), (byte)(60 + hash * 5 % 50)));
        Foreground = Brushes.White;

        var input = new TextBox { Margin = new Thickness(0, 8, 0, 8), Padding = new Thickness(4) };
        AutomationProperties.SetName(input, $"入力 {name}");
        input.TextChanged += (_, _) => Log.Write("typed", new { room = name, text = input.Text });

        var hang = Button($"8秒固まる {name}", () => { Log.Write("hang", new { room = name }); Thread.Sleep(8000); Log.Write("awake", new { room = name }); });
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            StaysOpen = false, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
            Child = new Border { Background = Brushes.Gold, Padding = new Thickness(30), Child = new TextBlock { Text = $"ポップアップ {name}" } },
        };
        popup.Closed += (_, _) => Log.Write("popup-closed", new { room = name });
        var open = Button($"ポップアップ {name}", () => { popup.IsOpen = true; Log.Write("popup-open", new { room = name }); });
        popup.PlacementTarget = open;
        var dialog = Button($"ダイアログ {name}", () => new Window
        {
            Title = $"ダイアログ {name}", Owner = this, Width = 260, Height = 140,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = "部屋が出したダイアログ",
        }.ShowDialog());

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children = { new TextBlock { Text = $"部屋 {name}（PID {Environment.ProcessId}）", FontSize = 24 }, input, hang, open, popup, dialog },
        };
        Activated += (_, _) => { Log.Write("activated", new { room = name }); input.Focus(); };
        Closed += (_, _) => Log.Write("closed", new { room = name });
    }

    private static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 4, 0, 4), Padding = new Thickness(10, 4, 10, 4), HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => click();
        return button;
    }
}
