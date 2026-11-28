using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>Diff の一覧で長いファイル名を真ん中で省くとき、残す末尾（最後の語＋拡張子）。</summary>
public sealed class DiffFileNameTrimTests
{
    [Theory]
    [InlineData("DetachedPaneWindow.xaml.cs", "Window.xaml.cs")]
    [InlineData("DetachedWindowManager.cs", "Manager.cs")]
    [InlineData("DiffSessionViewModel.CommitPicker.cs", "Picker.cs")]
    [InlineData("snake_case_long_name.py", "name.py")]
    [InlineData("Short.cs", "Short.cs")]
    [InlineData("abcdefghijklmnopqrstuvwxyz.txt", "uvwxyz.txt")]
    public void 最後の語と拡張子を残す(string name, string tail)
        => Assert.Equal(tail, name[^DiffFileTreeNode.TailLength(name)..]);
}
