using System.Windows;
using System.Windows.Input;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// 「Claude Code に頼む」（§24.114）の入力欄。宛先（どの Claude Code か）と場所（選んだ行）を見せ、頼みごとを書いてもらう。
/// Enter で送る・Shift+Enter で改行・Esc でやめる（Claude Code の入力欄と同じ手）。送るのは呼んだ側。
/// </summary>
public partial class ClaudeInstructionDialog : Window
{
    private static readonly System.Windows.Media.Geometry PlusIcon =
        System.Windows.Media.Geometry.Parse("M6,1 L6,11 M1,6 L11,6");

    private ClaudeInstructionDialog()
    {
        InitializeComponent();
        foreach (var preset in Services.DiffClaudeRequest.Presets)
        {
            var button = new System.Windows.Controls.Button
            {
                Content = preset.Label,
                ToolTip = $"「{preset.Note}」を欄に入れる（続けて書き足せる）",
                Margin = new Thickness(0, 0, 2, 0),
            };
            button.SetResourceReference(StyleProperty, "PaneHeaderGhostButton");
            button.Tag = PlusIcon;   // 「欄に入れる」の印（枠の無いボタンでも押せるものだと分かる）
            button.Click += (_, _) => InsertPreset(preset.Note);
            PresetPanel.Children.Add(button);
        }
    }

    /// <summary>決まった文を欄に入れる。空ならそれだけ、書いてあれば次の行に足す。キャレットは末尾（続けて書き足す）。</summary>
    internal void InsertPreset(string note)
    {
        var text = InstructionBox.Text.TrimEnd();
        InstructionBox.Text = text.Length == 0 ? note : text + "\n" + note;
        InstructionBox.Focus();
        InstructionBox.CaretIndex = InstructionBox.Text.Length;
    }

    /// <summary>開いて頼みごとを返す（前後の空白は除く）。やめたら null。<paramref name="draft"/> は Claude の入力欄の書きかけ：
    /// 持ってこられるなら欄の頭に入れる（送ると Claude の入力欄はこの中身に入れ替わる）。</summary>
    public static string? Ask(Window? owner, string target, string place, Services.ClaudePromptDraft? draft = null)
    {
        var dialog = new ClaudeInstructionDialog { Owner = owner };
        dialog.SetHeaderForPreview(target, place);
        dialog.ShowDraft(draft);
        dialog.Loaded += (_, _) =>
        {
            dialog.InstructionBox.Focus();
            dialog.InstructionBox.CaretIndex = dialog.InstructionBox.Text.Length;
        };
        return dialog.ShowDialog() == true ? dialog.InstructionBox.Text.Trim() : null;
    }

    /// <summary>書きかけを欄に入れて知らせる。貼り付け・画像を含むものは持ってこず、後ろに続くことを知らせる。</summary>
    public void ShowDraft(Services.ClaudePromptDraft? draft)
    {
        if (draft is null || draft.Text.Length == 0)
        {
            DraftText.Visibility = Visibility.Collapsed;
            return;
        }
        DraftText.Visibility = Visibility.Visible;
        if (draft.CanTake)
        {
            InstructionBox.Text = draft.Text + "\n";
            DraftText.Text = "Claude の入力欄の書きかけを入れました（送ると、Claude の入力欄はこの中身に入れ替わります）";
            DraftText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "FgDim");
        }
        else
        {
            DraftText.Text = "Claude の入力欄に貼り付け・画像を含む書きかけがあります。持ってこられないので、送るとその後ろに続きます";
            DraftText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Fg");   // 貼り付けが後ろに続くことは気づいてほしいので、薄くしない
        }
    }

    /// <summary>ハーネスで撮るための窓（開かない）。</summary>
    public static ClaudeInstructionDialog CreateForPreview(string target, string place)
    {
        var dialog = new ClaudeInstructionDialog();
        dialog.SetHeaderForPreview(target, place);
        return dialog;
    }

    /// <summary>宛先と場所を書き換える（ハーネスで長い名前を撮る）。</summary>
    public void SetHeaderForPreview(string target, string place)
    {
        TargetText.Text = $"{target}に頼む";
        PlaceText.Text = place;
    }

    /// <summary>窓の中身を外して返す（ハーネスで別の枠に載せて撮る）。</summary>
    public FrameworkElement DetachContentForPreview()
    {
        var content = (FrameworkElement)Content;
        Content = null;
        return content;
    }

    /// <summary>決まった文を入れる（ハーネスが撮る）。</summary>
    public void InsertPresetForPreview(int index) => InsertPreset(Services.DiffClaudeRequest.Presets[index].Note);

    /// <summary>頼みごとの欄（ハーネスが文字を入れる）。</summary>
    public System.Windows.Controls.TextBox InstructionInput => InstructionBox;

    /// <summary>送る（ハーネスが空で送ったときの知らせを撮る。ShowDialog していない窓では DialogResult を書かない）。</summary>
    public void TrySendForPreview()
    {
        if (string.IsNullOrWhiteSpace(InstructionBox.Text))
            ShowEmptyError();
    }

    private void OnInstructionKeyDown(object sender, KeyEventArgs e)
    {
        // 変換中の Enter は IME が持つ（e.Key は ImeProcessed になる）。確定済みの Enter だけ送る。
        if (e.Key != Key.Enter)
            return;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            return;   // Shift+Enter は改行（AcceptsReturn に任せる）
        e.Handled = true;
        OnSend(sender, e);
    }

    private void OnSend(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InstructionBox.Text))
        {
            ShowEmptyError();
            InstructionBox.Focus();
            return;
        }
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void ShowEmptyError()
    {
        HintText.Text = "頼みごとを書いてください";
        HintText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Error");
    }
}
