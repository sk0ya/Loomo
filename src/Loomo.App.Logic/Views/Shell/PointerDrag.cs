namespace sk0ya.Loomo.App.Views;

/// <summary>掴んだ物を、マウスを捕捉して離すまで追う。部屋の中のドラッグに OLE の <c>DoDragDrop</c> は使わない——人が Esc を
/// 押していなくても始まった直後に取り消される環境があり、どこへも落とせなかった（2026-12-31）。
/// 押したボタンから捕捉を取り上げるので、離してもクリックにはならない。</summary>
/// <param name="window">Esc を聞く窓。</param>
/// <param name="surface">捕捉する要素（落とし先を全部含むもの）。カーソルもここへ付ける。</param>
/// <param name="ghost">カーソルに付いてくるアイコン。親は <paramref name="surface"/> に重ねた Canvas。</param>
public sealed class PointerDrag(Window window, FrameworkElement surface, ContentControl ghost)
{
    private const double GhostGap = 24;
    private Func<bool>? _follow;
    private Action<bool>? _end;

    /// <summary>追い始める。捕捉できない・もう何かを運んでいるなら false（何も呼ばない）。</summary>
    /// <param name="icon">付いてくるアイコンの中身。</param>
    /// <param name="follow">動くたびに呼ぶ。落とし先の印を直し、ここで離せるなら true を返す。</param>
    /// <param name="end">終わりに 1 回だけ呼ぶ。印を片付け、true なら落とす（落とせる所で離したときだけ true）。</param>
    public bool Begin(object? icon, Func<bool> follow, Action<bool> end)
    {
        if (_end is not null || !Mouse.Capture(surface))
            return false;
        (_follow, _end) = (follow, end);
        ghost.Content = icon;
        ghost.Visibility = Visibility.Visible;
        surface.MouseMove += OnMove;
        surface.MouseLeftButtonUp += OnUp;
        surface.LostMouseCapture += OnLostCapture;
        window.PreviewKeyDown += OnKeyDown;
        Follow();
        return true;
    }

    private bool Follow()
    {
        var at = Mouse.GetPosition(surface);
        // カーソルの真下に置くと、縁の帯では挿入位置の線を隠す。窓の内側へずらして添える。
        Canvas.SetLeft(ghost, at.X < surface.ActualWidth / 2 ? at.X + GhostGap : at.X - GhostGap - ghost.Width);
        Canvas.SetTop(ghost, at.Y - ghost.Height / 2);
        var accepted = _follow!();
        surface.Cursor = accepted ? Cursors.Hand : Cursors.No;
        return accepted;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            Follow();
        else
            End(commit: false);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        End(Follow());
    }

    private void OnLostCapture(object sender, MouseEventArgs e)
    {
        if (!ReferenceEquals(Mouse.Captured, surface))
            End(commit: false);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        e.Handled = true;
        End(commit: false);
    }

    private void End(bool commit)
    {
        if (_end is not { } end)
            return;
        (_follow, _end) = (null, null);   // 捕捉を放すと LostMouseCapture で戻ってくるので、先に空ける
        surface.MouseMove -= OnMove;
        surface.MouseLeftButtonUp -= OnUp;
        surface.LostMouseCapture -= OnLostCapture;
        window.PreviewKeyDown -= OnKeyDown;
        if (ReferenceEquals(Mouse.Captured, surface))
            Mouse.Capture(null);
        surface.ClearValue(FrameworkElement.CursorProperty);
        ghost.Visibility = Visibility.Collapsed;
        ghost.Content = null;
        end(commit);
    }
}
