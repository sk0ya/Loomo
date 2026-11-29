using System.Windows.Media;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>カラーピッカーの「テーマの色から」に並べる 1 色（欄の名前と色）。
/// 中身は <see cref="UserThemeEditorViewModel.PaletteFor"/> が決め、ピッカー（Views.ColorPicker）は並べるだけ。</summary>
public sealed record PaletteChip(string Label, Color Color)
{
    public Brush Brush { get; } = new SolidColorBrush(Color);
}
