using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Editor.Controls;
using Editor.Controls.Themes;
using Editor.Core.Engine;
using Editor.Core.Models;

namespace ViewHarness.Scenes;

/// <summary>
/// エディタのコマンドライン（Vim の :）の見せ方：入力欄のキャレット（途中・末尾）、複数行のメッセージの一覧
/// （:ls :reg :help など・長い行）、履歴窓（q: の Normal と Insert）。明色・暗色・ハイコントラストのテーマで並べる。
/// </summary>
public sealed class EditorCommandLineScene : IScene
{
    // 1 枚が画面の高さに収まるよう、エディタのテーマは環境変数 VH_EDITOR_THEMES で選ぶ（既定は明色と暗色）
    private static readonly string[] Themes =
        (Environment.GetEnvironmentVariable("VH_EDITOR_THEMES") ?? "light").Split(',');

    public string Name => "editor-commandline";
    public string Description => "エディタのコマンドライン：入力欄のキャレット・複数行のメッセージの一覧・履歴窓（q:）";
    public Size Size => new(1000, 660 * Themes.Length);

    public FrameworkElement Build()
    {
        var root = new StackPanel();
        var presets = typeof(sk0ya.Loomo.App.App).Assembly.GetType("sk0ya.Loomo.App.Services.EditorThemePresets", throwOnError: true)!;
        var tryGet = presets.GetMethod("TryGet", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;

        foreach (var name in Themes)
        {
            var theme = (EditorTheme)tryGet.Invoke(null, [name])!;
            root.Children.Add(Label($"{name}：入力欄（キャレットが途中）", theme));
            var caretMid = NewBar(theme, VimMode.Command);
            caretMid.UpdateCommandLine(":%s/foo/bar/g", 7);
            root.Children.Add(caretMid);

            root.Children.Add(Label($"{name}：入力欄（キャレットが末尾）", theme));
            var caretEnd = NewBar(theme, VimMode.Command);
            caretEnd.UpdateCommandLine(":e src/Loomo.App/Views/Shell/Editor/ShellWindow.VimCommands.cs", 999);   // 末尾（長さより大きい値は末尾に寄る）
            root.Children.Add(caretEnd);

            root.Children.Add(Label($"{name}：複数行のメッセージ（:ls）", theme));
            var list = NewBar(theme, VimMode.Normal);
            list.ShowMessage(string.Join("\n",
                "  1 %a + \"C:\\Projects\\Loomo\\src\\Loomo.App\\Views\\Shell\\Editor\\ShellWindow.VimCommands.cs\"  line 120",
                "  2 #    \"C:\\Projects\\Editor\\src\\Editor.Core\\Engine\\ExCommandProcessor.cs\"  line 3",
                "  3      \"README.md\"  line 1",
                "  4      \"とても長い名前のファイルを開いたときにこの一覧がどう見えるかを確かめるための行.txt\"  line 1"),
                maxHeight: 220);
            root.Children.Add(list);

            root.Children.Add(Label($"{name}：履歴窓（q:・Normal）", theme));
            var window = NewBar(theme, VimMode.Normal);
            window.ShowCommandWindow("コマンドの履歴（Enter で実行・Ctrl+C か :q で閉じる）",
                ["set nu", "%s/foo/bar/g", "g/TODO/normal A;", "wq", ""], cursorLine: 2, cursorColumn: 4, insert: false, status: "");
            root.Children.Add(window);

            root.Children.Add(Label($"{name}：履歴窓（Insert で直している）", theme));
            var insert = NewBar(theme, VimMode.Normal);
            insert.ShowCommandWindow("コマンドの履歴（Enter で実行・Ctrl+C か :q で閉じる）",
                ["set nu", "%s/foo/baz/g"], cursorLine: 1, cursorColumn: 9, insert: true, status: "-- INSERT --");
            root.Children.Add(insert);
            root.Children.Add(new Border { Height = 16 });
        }
        return root;
    }

    private static VimStatusBar NewBar(EditorTheme theme, VimMode mode)
    {
        var bar = new VimStatusBar { Theme = theme };
        bar.UpdateMode(mode);
        bar.UpdateFile(@"C:\work\ShellWindow.VimCommands.cs", modified: true, "dos", "utf-8");
        bar.UpdateGitBranch("main");
        bar.UpdateCursor(new CursorPosition(119, 4), 480);
        return bar;
    }

    private static FrameworkElement Label(string text, EditorTheme theme) => new Border
    {
        Background = theme.Background,
        Padding = new Thickness(8, 6, 8, 2),
        Child = new TextBlock { Text = text, Foreground = theme.Foreground },
    };
}
