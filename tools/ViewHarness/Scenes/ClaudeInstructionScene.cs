using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>Diff の「Claude Code に頼む…」の入力欄（§24.114）。窓の枠は外し、中身だけを撮る。
/// 状態：開いたところ（空）・長いタブ名と長い場所と複数行の頼みごと・空のまま送ったときの知らせ。</summary>
public sealed class ClaudeInstructionScene : IScene
{
    private ClaudeInstructionDialog? _dialog;

    public string Name => "claude-instruction";
    public string Description => "Diff の「Claude Code に頼む…」の入力欄（宛先・場所・頼みごと）";
    public Size Size => new(600, 440);

    public FrameworkElement Build()
    {
        _dialog = ClaudeInstructionDialog.CreateForPreview("Claude Code（Diff の右クリック）", "Main.cs 12–18 行");
        return new Border
        {
            Background = (Brush)Application.Current.FindResource("Panel"),
            Child = _dialog.DetachContentForPreview(),
        };
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root)
    {
        var dialog = _dialog!;
        yield return new SceneStep("long", () =>
        {
            dialog.SetHeaderForPreview(
                "Claude Code（左右並びの差分を WinMerge のように読む：見取り図の帯・書き換えの色・行の詳細）",
                "DiffSessionViewModel.CommitPicker.cs の前の版 1204–1288 行（選んだ行を抜き出して渡す）");
            dialog.InstructionInput.Text = "この分岐は要らないはず。\n消して、代わりに上の ApplyWholeScope に寄せて。\nテストも直して。";
        });
        yield return new SceneStep("preset", () =>
        {
            dialog.InstructionInput.Text = "";
            dialog.InsertPresetForPreview(0);
            dialog.InstructionInput.AppendText("特に null を返すようにした理由。");
        });
        yield return new SceneStep("draft", () =>
        {
            dialog.InstructionInput.Text = "";
            dialog.ShowDraft(new sk0ya.Loomo.App.Services.ClaudePromptDraft("さっきの ApplyWholeScope、名前が分かりにくい", false));
        });
        yield return new SceneStep("draft-attachment", () =>
        {
            dialog.InstructionInput.Text = "";
            dialog.ShowDraft(new sk0ya.Loomo.App.Services.ClaudePromptDraft("[Pasted text #1 +20 lines] これを見て", true));
        });
        yield return new SceneStep("empty-error", () =>
        {
            dialog.InstructionInput.Text = "";
            dialog.TrySendForPreview();
        });
    }
}
