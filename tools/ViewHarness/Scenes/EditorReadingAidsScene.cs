using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Editor.Controls;
using Editor.Controls.Themes;

namespace ViewHarness.Scenes;

/// <summary>
/// エディタの読み書きを助ける表示：スクロールしても上に残る関数・クラスの見出し行（sticky lines）、
/// 上端のパンくず（エディタの文字の大きさに合わせる）、ヤンクした範囲の一瞬の光り。
/// 明色 14px・暗色 20px・ハイコントラスト 20px で並べる。本物の VimEditorControl に C# のファイルを読ませる
/// （言語サーバーは無いので、見出しは字面からの推定＝パンくずと同じ経路）。
/// </summary>
public sealed class EditorReadingAidsScene : IScene
{
    private static readonly (string Theme, double FontSize)[] Cases =
        [("light", 14), ("monokai", 20), ("highcontrast", 20)];

    private readonly List<VimEditorControl> _editors = [];

    public string Name => "editor-reading-aids";
    public string Description => "エディタの見出し行（スクロールしても上に残る）・パンくず・ヤンクの光り・括弧の色分け・画面内ジャンプの札（文字 14／20px）";
    public Size Size => new(1000, 270 * Cases.Length);

    public FrameworkElement Build()
    {
        var presets = Type.GetType("sk0ya.Loomo.App.Services.EditorThemePresets, sk0ya.Loomo.App.Parts", throwOnError: true)!;
        var tryGet = presets.GetMethod("TryGet", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var path = Path.Combine(Path.GetTempPath(), "loomo-viewharness-reading-aids", "OrderProcessor.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, SampleSource());

        var root = new StackPanel();
        foreach (var (themeName, fontSize) in Cases)
        {
            var theme = (EditorTheme)tryGet.Invoke(null, [themeName])!;
            root.Children.Add(new TextBlock
            {
                Text = $"{themeName}・エディタの文字 {fontSize}px",
                Margin = new Thickness(4, 6, 0, 2),
            });
            var editor = new VimEditorControl { Height = 220 };
            editor.SetTheme(theme);
            editor.SetFont("Consolas", fontSize);
            editor.LoadFile(path);
            _editors.Add(editor);
            root.Children.Add(editor);
        }
        return root;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root)
    {
        yield return new SceneStep("inside-method", () =>
        {
            // ValidateItems の本文の途中（クラスとメソッドの見出しが上に残る）。カーソルは画面の中ほど。
            foreach (var editor in _editors)
            {
                editor.ExecuteCommand("normal 40Gzt");
                editor.ExecuteCommand("normal 6j");
            }
        });
        yield return new SceneStep("nested-lambda", () =>
        {
            // 入れ子のローカル関数の中：3 段（クラス・メソッド・ローカル関数）。
            foreach (var editor in _editors)
            {
                editor.ExecuteCommand("normal 66Gzt");
                editor.ExecuteCommand("normal 5j");
            }
        });
        yield return new SceneStep("jump-labels", () =>
        {
            // 画面内ジャンプの札（.vimrc の s＝:vsc ツール.InvokePeasyMotion と同じ）。括弧の色分けもこの画で見る。
            foreach (var editor in _editors)
                editor.ExecuteCommand("JumpWord");
        });
        yield return new SceneStep("yank-flash", () =>
        {
            foreach (var editor in _editors)
                editor.ExecuteCommand("normal yy");
        });
    }

    private static string SampleSource()
    {
        var lines = new List<string>
        {
            "using System;",
            "using System.Collections.Generic;",
            "",
            "namespace Shop.Orders;",
            "",
            "/// <summary>注文を検証して確定する。</summary>",
            "public sealed class OrderProcessor",
            "{",
            "    private readonly IInventory _inventory;",
            "",
            "    public OrderProcessor(IInventory inventory)",
            "    {",
            "        _inventory = inventory;",
            "    }",
            "",
        };
        // 38 行目あたりから ValidateItems（長いメソッド）。
        while (lines.Count < 35) lines.Add("");
        lines.Add("    public IReadOnlyList<string> ValidateItems(IReadOnlyList<OrderItem> items, bool strict)");
        lines.Add("    {");
        lines.Add("        var errors = new List<string>();");
        for (int i = 0; i < 20; i++)
            lines.Add($"        if (items[{i}].Quantity <= 0) errors.Add(Format(\"数量が 0 以下です\", items[{i}].Sku, {i}));");
        lines.Add("        return errors;");
        lines.Add("    }");
        lines.Add("");
        lines.Add("    public void Commit(Order order)");
        lines.Add("    {");
        lines.Add("        void Reserve(OrderItem item)");
        lines.Add("        {");
        for (int i = 0; i < 20; i++)
            lines.Add($"            _inventory.Reserve(item.Sku, item.Quantity, attempt: {i});");
        lines.Add("        }");
        lines.Add("        foreach (var item in order.Items) Reserve(item);");
        lines.Add("    }");
        lines.Add("}");
        return string.Join("\r\n", lines) + "\r\n";
    }
}
