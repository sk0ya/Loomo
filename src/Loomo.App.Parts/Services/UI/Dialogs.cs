namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 人の決定を待つモーダル（確認・1 行入力）の入口。単純な結果通知は <see cref="ToastService"/> を使う。
/// 見た目（Views.LoomoMessageBox・Views.InputDialog）はこのアセンブリから見えないので、App が起動時に
/// <see cref="Use"/> で渡す。引数と既定値は LoomoMessageBox.Show・InputDialog.Prompt と同じ。
/// </summary>
internal static class Dialogs
{
    /// <summary>確認の見た目（LoomoMessageBox.Show の全引数版）。</summary>
    public delegate MessageBoxResult MessageView(Window? owner, string text, string caption,
        MessageBoxButton buttons, MessageBoxImage icon, MessageBoxResult? defaultResult);

    /// <summary>1 行入力の見た目（InputDialog.Prompt）。取り消しは null。</summary>
    public delegate string? PromptView(Window? owner, string title, string prompt, string initial,
        bool selectNameOnly, bool allowEmpty, bool multiline, bool password);

    private static MessageView? _message;
    private static PromptView? _prompt;

    /// <summary>見た目を渡す（App の起動時に 1 回）。</summary>
    public static void Use(MessageView message, PromptView prompt)
    {
        _message = message;
        _prompt = prompt;
    }

    private static MessageView MessageImpl => _message
        ?? throw new InvalidOperationException("確認の表示先が未設定（App の起動時に Dialogs.Use を呼ぶ）");

    private static PromptView PromptImpl => _prompt
        ?? throw new InvalidOperationException("入力欄の表示先が未設定（App の起動時に Dialogs.Use を呼ぶ）");

    /// <summary>確認を出して答えを待つ。<paramref name="owner"/> が無ければいま手前の窓の上に出す。</summary>
    public static MessageBoxResult Message(Window? owner, string text, string caption = "Loomo",
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult? defaultResult = null)
        => MessageImpl(owner, text, caption, buttons, icon, defaultResult);

    /// <summary>確認を出して答えを待つ（いま手前の窓の上に出す）。</summary>
    public static MessageBoxResult Message(string text, string caption = "Loomo",
        MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None,
        MessageBoxResult? defaultResult = null)
        => MessageImpl(null, text, caption, buttons, icon, defaultResult);

    /// <summary>「はい」と答えたか。</summary>
    public static bool Confirm(string text, string caption, MessageBoxImage icon = MessageBoxImage.Warning)
        => Message(Application.Current?.MainWindow, text, caption, MessageBoxButton.YesNo, icon) == MessageBoxResult.Yes;

    /// <summary>1 行（または複数行）を入力してもらう。取り消しは null。</summary>
    public static string? Prompt(Window? owner, string title, string prompt, string initial = "",
        bool selectNameOnly = false, bool allowEmpty = false, bool multiline = false, bool password = false)
        => PromptImpl(owner, title, prompt, initial, selectNameOnly, allowEmpty, multiline, password);
}
