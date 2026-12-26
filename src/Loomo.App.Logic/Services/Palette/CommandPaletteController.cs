using System.Windows.Controls;
using System.Windows.Documents;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// コマンドパレット（部屋全体の操作統一・§24.2）の振る舞い。移動・ペイン表示・タブ・サイドバー・ワークスペース切替といった既存操作に
/// 名前を付けて検索して実行する。一覧は開くたびに部屋の今の状態から組み直す（<c>buildRoomCommands</c>）。絞り込みは
/// <see cref="PaletteFilter"/>、先頭1文字（/ # @ :）で「探して飛ぶ」側へ切り替わり（<see cref="PaletteQuery"/>）、選んでいる場所は
/// 開かずに右半分でプレビューする。右半分はコマンドのときも空けず、選んでいるコマンドの詳細を出す——探し方を切り替えても箱と列の
/// 大きさが変わらないので、目で追っている行が横へ流れない。
/// <para>見た目（オーバーレイ・入力欄・案内・一覧）は ShellWindow の XAML の要素で、ここへはその要素だけを渡す。</para>
/// </summary>
/// <param name="buildRoomCommands">部屋の操作の一覧（開くたびに呼ぶ）。</param>
/// <param name="selectionSeed">いま焦点のあるペインで選んでいる文字列（最初の検索語にする・§24.2.3）。</param>
/// <param name="refocus">閉じたあと、元のペインへ焦点を戻す。</param>
/// <param name="openKeyboardSettings">キーボードショートカットの設定を、その語で絞って開く（§24.126）。</param>
internal sealed class CommandPaletteController(
    FrameworkElement overlay,
    TextBox input,
    TextBlock hint,
    TextBlock status,
    ListBox list,
    CommandPaletteViewController view,
    PaletteSearchCoordinator search,
    KeybindingService keybindings,
    IWorkspaceService workspace,
    Func<List<PaletteCommand>> buildRoomCommands,
    Func<string?> selectionSeed,
    Func<string?> activeEditorPath,
    Func<List<PaletteCommand>> recentTerminalCommands,
    Func<PaletteTarget, Task> openTarget,
    Action refocus,
    Action<string> openKeyboardSettings)
{
    private IReadOnlyList<PaletteCommand> _commands = Array.Empty<PaletteCommand>();
    private PaletteCommandHistory? _history;

    /// <summary>いまの一覧が部屋の操作の一覧か（特定の候補から選ばせる一覧は履歴に残さない）。</summary>
    private bool _showsRoomCommands;

    /// <summary>項目を選ばずに閉じられた（Escape・外側クリック・一覧の差し替え）ときに1回だけ呼ぶ。
    /// パレットを「選んでもらう問い」として使う側（タスクの pickString 入力）が、取り消しを知るため。</summary>
    private Action? _dismissed;

    /// <summary>選んでいる行が動くたびに呼ぶ（「選んでもらう一覧」で、選ぶ前に試させる側＝カラーテーマの試着）。閉じたら外す。</summary>
    private Action<PaletteCommand>? _highlighted;

    private CommandPaletteSearchPresenter? _searchPresenter;
    private CommandPaletteSearchPresenter SearchPresentation
        => _searchPresenter ??= new CommandPaletteSearchPresenter(
            search, view, status, () => IsOpen, JumpTo);

    /// <summary>実行した部屋の操作の履歴（§24.37）。開いただけの一覧の先頭に最近使ったものを出す。</summary>
    public PaletteCommandHistory History => _history ??= new PaletteCommandHistory(PaletteCommandHistory.DefaultPath());

    public bool IsOpen => overlay.Visibility == Visibility.Visible;

    /// <summary>パレットが開いていて、いま並んでいるのが <paramref name="items"/>（同じ一覧のインスタンス）か。</summary>
    public bool IsShowing(IReadOnlyList<PaletteCommand>? items) => IsOpen && items is not null && ReferenceEquals(_commands, items);

    /// <summary>パレットを開くキー（<c>palette.open</c> / <c>palette.openFromPrefix</c>）の実体。
    /// <b>外からなら開く、中でもう一度押したら検索対象を次へ回す</b>——検索ペインの Ctrl+Shift+F と同じ流儀で、覚えるキーを1本に保つ。</summary>
    public void OpenOrCycle()
    {
        if (IsOpen)
        {
            CycleMode(+1);
            return;
        }
        Open(PaletteMode.All);
    }

    /// <summary>
    /// パレットを開く。<paramref name="mode"/> のプレフィックスを入れた状態で開くので、「ファイルへ移動」のショートカットから開けば
    /// そのまま打ち始められる。<b>開いている最中に同じ種類のキーを押したら、開き直さずその場で探し方だけ変える</b>（打った語を捨てないため）。
    /// <para><paramref name="commands"/> を渡すと一覧をそれだけに絞って開く（「最近のコマンドを選び直す」など、部屋の操作全体ではなく
    /// 特定の候補から選ばせたいとき）。開いている最中なら一覧だけ差し替える。</para>
    /// </summary>
    public void Open(PaletteMode mode, IReadOnlyList<PaletteCommand>? commands = null)
    {
        if (IsOpen)
        {
            if (commands is not null)
            {
                TakeDismissed()?.Invoke();
                _commands = commands;
                _showsRoomCommands = false;
                input.Text = PaletteQuery.PrefixOf(mode);
                input.CaretIndex = input.Text.Length;
                Refilter();
                input.Focus();
                return;
            }
            SetMode(mode);
            return;
        }
        // 選んでいる語を最初の検索語に（§24.2.3）。パレットが焦点を取る前に、いまの焦点の持ち主から読む。
        var seed = commands is null ? PaletteSelectionSeed.For(mode, selectionSeed()) : null;
        _showsRoomCommands = commands is null;
        _commands = commands ?? History.Order(buildRoomCommands());
        overlay.Visibility = Visibility.Visible;
        SetHint(mode);
        UpdateBoxSize();
        var prefix = PaletteQuery.PrefixOf(mode);
        input.Text = prefix + seed;
        // 検索語は選んだ状態で置く：そのまま Enter で探せて、打てば置き換わる。
        if (seed is not null) input.Select(prefix.Length, seed.Length);
        else input.CaretIndex = input.Text.Length;
        Refilter();
        input.Focus();
    }

    /// <summary>選んでもらう一覧を出す。選ばずに閉じたら <paramref name="onDismissed"/> を呼ぶ。</summary>
    public void ShowChoice(IReadOnlyList<PaletteCommand> items, Action onDismissed)
    {
        Open(PaletteMode.Command, items);
        _dismissed = onDismissed;
    }

    /// <summary>選んでもらう一覧を出し、選んでいる行が動くたびに <paramref name="onHighlighted"/> を呼ぶ（試着）。
    /// 開いた直後は <paramref name="selectedIndex"/> の行を選んでおく（いまの値の行）。選ばずに閉じたら <paramref name="onDismissed"/>。</summary>
    public void ShowChoice(IReadOnlyList<PaletteCommand> items, Action onDismissed, Action<PaletteCommand> onHighlighted, int selectedIndex)
    {
        _highlighted = null;   // 開くときの最初の選択では試着しない（いまの値そのものなので）
        Open(PaletteMode.Command, items);
        _dismissed = onDismissed;
        if (selectedIndex >= 0 && selectedIndex < list.Items.Count)
            Select(selectedIndex);
        _highlighted = onHighlighted;
    }

    /// <summary>探し方の案内をそのままクリックできるようにし、選択中のモードをアクセント色で示す。</summary>
    private void SetHint(PaletteMode activeMode)
    {
        hint.Inlines.Clear();
        for (var i = 0; i < PaletteHintPolicy.Modes.Count; i++)
        {
            if (i > 0)
                hint.Inlines.Add(new Run("    "));

            var (mode, label) = PaletteHintPolicy.Modes[i];
            var link = new Hyperlink(new Run(label))
            {
                Tag = mode,
                Cursor = Cursors.Hand,
                TextDecorations = null,
                FontWeight = mode == activeMode ? FontWeights.SemiBold : FontWeights.Normal,
            };
            link.SetResourceReference(TextElement.ForegroundProperty, mode == activeMode ? "Accent" : "FgDim");
            link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
            link.MouseLeave += (_, _) => link.TextDecorations = null;
            link.Click += (_, _) => SetMode(mode);
            hint.Inlines.Add(link);
        }

        var switchHint = PaletteQuery.HintWith(
            keybindings.For("palette.nextScope")?.Format(), keybindings.For("palette.open")?.Format());
        if (switchHint != PaletteQuery.ModesHint)
            hint.Inlines.Add(new Run(switchHint[PaletteQuery.ModesHint.Length..]));
    }

    /// <summary>検索対象（探し方）を1つ進める／戻す（<c>palette.nextScope</c> ／ <c>palette.previousScope</c>）。</summary>
    public void CycleMode(int direction)
    {
        if (!IsOpen)
            return;
        SetMode(PaletteQuery.NextMode(PaletteQuery.Parse(input.Text).Mode, direction));
    }

    /// <summary>打った語はそのままに、探し方（先頭のプレフィックス）だけ差し替える。入力欄の TextChanged 経由で一覧・プレビューも組み直る。</summary>
    private void SetMode(PaletteMode mode)
    {
        if (!IsOpen)
            return;
        input.Text = PaletteQuery.Parse(input.Text).ToInput(mode);
        input.CaretIndex = input.Text.Length;
        input.Focus();
    }

    /// <summary>大きさの基準はウィンドウではなくオーバーレイ自身（＝実際に被せている領域）。ウィンドウ幅で計算すると、袖やドックで
    /// 狭まった領域から箱がはみ出し、左右が切れて項目名が読めなくなる。</summary>
    private void UpdateBoxSize() => view.UpdateSize(overlay.ActualWidth, overlay.ActualHeight);

    public void OnOverlaySizeChanged()
    {
        if (IsOpen)
            UpdateBoxSize();
    }

    public void Close(bool refocusPane)
    {
        if (!IsOpen)
            return;
        overlay.Visibility = Visibility.Collapsed;
        _highlighted = null;
        TakeDismissed()?.Invoke();
        search.Cancel();
        view.SetNavigation(false);
        if (refocusPane)
            refocus();
    }

    /// <summary>「探して飛ぶ」側（§24.2）。先頭1文字でモードを決め、コマンドのときだけ手元の一覧を絞り、それ以外は検索サービス／
    /// 言語サーバーへ投げて結果を一覧に出す。</summary>
    public void Refilter()
        => _ = SearchPresentation.RefilterAsync(
            input.Text, _commands, SetHint,
            activeEditorPath(), workspace.ToDisplayPath, recentTerminalCommands, workspace.FolderFor);

    /// <summary>選択が動くたびに、いま選んでいるものの中身を右の欄へ出し直す。場所（探して飛ぶ側）はファイルの中身、コマンドはその詳細
    /// ——どちらの探し方でも右の欄は空けない（§24.2）。</summary>
    public void ShowPreview()
    {
        if (!IsOpen)
            return;
        if (list.SelectedItem is not PaletteCommand command)
        {
            search.CancelPreview();
            view.ClearPreview();
            return;
        }
        _highlighted?.Invoke(command);
        if (command.Target is { } target)
            _ = LoadPreviewAsync(target);
        else
        {
            // 押す前に分かるのは「何の仲間か・キーがあるか」なので、それだけを出す（読み込みは要らないので同期）。
            search.CancelPreview();
            view.ShowPreviewDetail(PaletteCommandPreview.Create(command, KeyNote(command)));
        }
    }

    private async Task LoadPreviewAsync(PaletteTarget target)
    {
        var content = await search.PreviewAsync(target, workspace.ToDisplayPath(target.FullPath));
        // 「探して飛ぶ」側でなくても、場所を持つ行（最近の場所・ファイル構造など）は中身を見せる。
        // 待っている間に選択が動いていたら捨てる（追い越された読み込みで右の欄を戻さない）。
        if (content is null || !IsOpen || list.SelectedItem is not PaletteCommand { Target: { } selected }
            || selected != target)
            return;
        view.ShowPreview(content);
    }

    private Action? TakeDismissed()
    {
        var dismissed = _dismissed;
        _dismissed = null;
        return dismissed;
    }

    /// <summary>選んでいる行を実行する（Enter）。</summary>
    public void ExecuteSelection()
    {
        if (list.SelectedItem is PaletteCommand command)
            Execute(command);
    }

    /// <summary>その行を実行する（クリック・Enter）。閉じてから実行し、部屋の操作なら履歴に残す。</summary>
    public void Execute(PaletteCommand command)
    {
        _dismissed = null;
        Close(refocusPane: false);
        // 「$ ターミナル」の最近のコマンドなど、プレフィックスで出した一覧の行は部屋の操作ではないので残さない。
        if (_showsRoomCommands && _commands.Contains(command))
            History.Record(command);
        command.Execute();
    }

    /// <summary>その場所へ飛ぶ動作（行の Run）。プレビューで見ていた場所と同じ <see cref="PaletteTarget"/> を使うので、見えていた行と開いた行がズレない。</summary>
    public Action JumpTo(PaletteTarget target) => () => _ = openTarget(target);

    /// <summary>その行を選んで見えるところへ（開いた直後に、いま居る場所の行を選んでおく）。</summary>
    public void Select(int index)
    {
        list.SelectedIndex = index;
        list.ScrollIntoView(list.SelectedItem);
    }

    /// <summary>選んでいる行を動かす（<paramref name="delta"/> 行）。</summary>
    public void MoveSelection(int delta) => view.MoveSelection(delta);

    /// <summary>キーの割り当ての案内（部屋の操作の一覧の行だけ。選ばせる一覧・場所の行には出さない）。</summary>
    private string? KeyNote(PaletteCommand command)
    {
        if (!_showsRoomCommands || command.Target is not null)
            return null;
        var canBind = keybindings.CanBind(command.Id);
        if (!canBind)
            return null;
        var key = PaletteCommandHistory.KeyOf(command);
        var runs = History.Entries.FirstOrDefault(e => e.Key == key)?.Count ?? 0;
        var free = string.IsNullOrEmpty(command.Shortcut) && runs >= PaletteKeyAssignment.SuggestAfterRuns
            ? keybindings.FreeKeys() : Array.Empty<KeySequence>();
        return PaletteKeyAssignment.Note(command, canBind, runs, free);
    }

    /// <summary>
    /// 選んでいる行（<paramref name="command"/>）にキーを割り当てる一覧へ切り替える（Ctrl+Enter・右クリック・§24.126）。
    /// 割り当てられない行なら、そう言って一覧はそのまま。
    /// </summary>
    public void OfferKeyAssignment(PaletteCommand? command)
    {
        if (command is null)
            return;
        if (!_showsRoomCommands || command.Target is not null || !keybindings.CanBind(command.Id))
        {
            status.Text = "この行にはキーを割り当てられません";
            return;
        }
        var id = command.Id!;
        var choices = PaletteKeyAssignment.Choices(command, keybindings.FreeKeys(),
            assign: key =>
            {
                keybindings.Rebind(id, key);
                ToastService.Info(key is null
                    ? $"「{command.Title}」のキーを外しました"
                    : $"「{command.Title}」に {key.Format()} を割り当てました（キーボードショートカットの設定で変えられます）");
            },
            openSettings: () => openKeyboardSettings(command.Title));
        ShowChoice(choices, onDismissed: () => { });
    }

    /// <summary>入力欄のキー。扱ったら true。</summary>
    public bool OnInputKey(Key key)
    {
        if (key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            OfferKeyAssignment(list.SelectedItem as PaletteCommand);
            return true;
        }
        switch (key)
        {
            case Key.Escape:
                Close(refocusPane: true);
                return true;
            case Key.Enter:
                ExecuteSelection();
                return true;
            case Key.Down or Key.Up:
                view.MoveSelection(key == Key.Down ? 1 : -1);
                return true;
            case Key.PageDown or Key.PageUp:
                view.MoveSelection(key == Key.PageDown ? 10 : -10);
                return true;
            default:
                return false;
        }
    }
}
