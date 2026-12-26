using Editor.Core.Lsp;
using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// エディタの操作（<see cref="EditorCommandCatalog"/>）を前に出ているエディタへ渡す（§24.2）。コマンドパレットと
/// キーが同じ ID からここへ入る。本文を変える操作はエディタの <c>:</c> コマンドか LSP の編集として当てるので、
/// どれも「元に戻す」1 回で戻る。表示の切り替えは設定画面と同じ <see cref="SettingsViewModel"/> の項目を裏返す
/// （設定へ保存され、開いている全エディタへ効き、設定画面のチェックとも食い違わない）。
/// </summary>
internal sealed class EditorCommandsFeature
{
    private readonly RoomTabs _tabs;
    private readonly SettingsViewModel _settings;
    private readonly IRoomStatus _status;
    private readonly EncodingInspectionFeature _encoding;

    public EditorCommandsFeature(RoomTabs tabs, SettingsViewModel settings, IRoomStatus status, EncodingInspectionFeature encoding)
    {
        _tabs = tabs;
        _settings = settings;
        _status = status;
        _encoding = encoding;
    }

    private VimEditorControl? ActiveControl => _tabs.ActiveEditor is { IsRealized: true } tab ? tab.Control : null;

    /// <summary>いま実行できるか（パレットに出すか）。</summary>
    public bool IsAvailable(string id)
    {
        if (EditorCommandCatalog.Find(id) is not { } command)
            return false;
        var control = ActiveControl;
        return command.Needs switch
        {
            EditorCommandNeeds.None => true,
            EditorCommandNeeds.Editor => control is not null,
            EditorCommandNeeds.FileEditor => control is { FilePath.Length: > 0, IsVirtualDocument: false },
            EditorCommandNeeds.Selection => control is { HasSelection: true },
            _ => false,
        };
    }

    public void Execute(string id)
    {
        if (!IsAvailable(id))
            return;
        var control = ActiveControl;
        switch (id)
        {
            case EditorCommandCatalog.SortLines: RunOnLines(control!, "sort"); break;
            case EditorCommandCatalog.SortLinesReverse: RunOnLines(control!, "sort!"); break;
            case EditorCommandCatalog.SortLinesUnique: RunOnLines(control!, "sort u"); break;
            case EditorCommandCatalog.SortLinesIgnoreCase: RunOnLines(control!, "sort i"); break;
            case EditorCommandCatalog.TrimTrailingWhitespace: RunOnLines(control!, @"s/\s\+$//e"); break;
            case EditorCommandCatalog.FormatSelection: RunOnLines(control!, "Format"); break;
            case EditorCommandCatalog.UpperCase: ReplaceSelection(control!, s => s.ToUpperInvariant()); break;
            case EditorCommandCatalog.LowerCase: ReplaceSelection(control!, s => s.ToLowerInvariant()); break;
            case EditorCommandCatalog.IndentToSpaces: ConvertIndent(control!, toSpaces: true); break;
            case EditorCommandCatalog.IndentToTabs: ConvertIndent(control!, toSpaces: false); break;
            case EditorCommandCatalog.ReloadFromDisk:
                if (control!.ReloadFromDisk())
                    _status.Show("ディスクから読み直しました（直前の内容には「元に戻す」で戻れます）。");
                break;
            case EditorCommandCatalog.CodeActions: control!.ExecuteCommand("CodeAction"); break;
            case EditorCommandCatalog.FixAll: control!.ExecuteCommand("FixAll"); break;
            case EditorCommandCatalog.ChangeLineEnding: _encoding.OpenEditorFileFormatPalette(lineEndings: true); break;
            case EditorCommandCatalog.ChangeEncoding: _encoding.OpenEditorFileFormatPalette(lineEndings: false); break;
            case EditorCommandCatalog.ToggleGitBlame: control!.ExecuteCommand("Gblame"); break;
            case EditorCommandCatalog.ToggleWordWrap: Toggle("長い行の折り返し", _settings.WordWrap, v => _settings.WordWrap = v); break;
            case EditorCommandCatalog.ToggleLineNumbers: Toggle("行番号", _settings.ShowLineNumbers, v => _settings.ShowLineNumbers = v); break;
            case EditorCommandCatalog.ToggleRelativeLineNumbers: Toggle("相対行番号", _settings.RelativeLineNumbers, v => _settings.RelativeLineNumbers = v); break;
            case EditorCommandCatalog.ToggleMinimap: Toggle("ミニマップ", _settings.ShowMinimap, v => _settings.ShowMinimap = v); break;
            case EditorCommandCatalog.ToggleIndentGuides: Toggle("インデントガイド", _settings.ShowIndentGuides, v => _settings.ShowIndentGuides = v); break;
            case EditorCommandCatalog.ToggleCurrentLine: Toggle("カーソル行の強調", _settings.HighlightCurrentLine, v => _settings.HighlightCurrentLine = v); break;
            case EditorCommandCatalog.ToggleWhitespace: Toggle("全角スペース・行末スペースの強調", _settings.HighlightWhitespace, v => _settings.HighlightWhitespace = v); break;
            case EditorCommandCatalog.ToggleInlayHints: Toggle("インレイヒント", _settings.ShowInlayHints, v => _settings.ShowInlayHints = v); break;
            case EditorCommandCatalog.ToggleAutoClosePairs: Toggle("括弧・引用符を自動で閉じる", _settings.AutoClosePairs, v => _settings.AutoClosePairs = v); break;
            case EditorCommandCatalog.ToggleStickyLines: Toggle("関数・クラスの見出し行を上に残す", _settings.StickyLines, v => _settings.StickyLines = v); break;
            case EditorCommandCatalog.ToggleBreadcrumb: Toggle("パンくず", _settings.ShowBreadcrumb, v => _settings.ShowBreadcrumb = v); break;
            case EditorCommandCatalog.ToggleYankHighlight: Toggle("ヤンクした範囲を光らせる", _settings.YankHighlight, v => _settings.YankHighlight = v); break;
            case EditorCommandCatalog.ToggleRainbowBrackets: Toggle("括弧の色分け", _settings.RainbowBrackets, v => _settings.RainbowBrackets = v); break;
            case EditorCommandCatalog.ToggleSmoothScrolling: Toggle("滑らかなスクロール", _settings.SmoothScrolling, v => _settings.SmoothScrolling = v); break;
        }
    }

    /// <summary>選んだ行（無ければファイル全体）へ <c>:</c> コマンドを当てる。</summary>
    private static void RunOnLines(VimEditorControl control, string command)
    {
        (int, int, int)? selection = control.HasSelection && control.SelectionAsLspRange() is { } range
            ? (range.Start.Line, range.End.Line, range.End.Character)
            : null;
        if (EditorTextCommands.LineRange(control.Text, selection) is { } lines)
            control.ExecuteCommand(lines + command);
    }

    private void ReplaceSelection(VimEditorControl control, Func<string, string> transform)
    {
        if (control.SelectionAsLspRange() is not { } range)
            return;
        var selected = control.SelectedText;
        var replaced = transform(selected);
        if (string.Equals(selected, replaced, StringComparison.Ordinal))
            return;
        if (!control.TryApplyLspTextEdits([new LspTextEdit(range, replaced)], expectedVersion: null, out var error))
            _status.Show($"選んだ文字を変えられませんでした：{error}");
    }

    private void ConvertIndent(VimEditorControl control, bool toSpaces)
    {
        var edits = EditorTextCommands.IndentEdits(control.Text, toSpaces, control.Engine.Options.TabStop);
        var label = toSpaces ? "空白" : "タブ";
        if (edits.Count == 0)
        {
            _status.Show($"インデントはもう{label}にそろっています。");
            return;
        }
        var lspEdits = edits
            .Select(e => new LspTextEdit(new LspRange(new LspPosition(e.Line, 0), new LspPosition(e.Line, e.OldLength)), e.NewIndent))
            .ToList();
        if (control.TryApplyLspTextEdits(lspEdits, expectedVersion: null, out var error))
            _status.Show($"{edits.Count} 行のインデントを{label}にそろえました（幅 {control.Engine.Options.TabStop}）。");
        else
            _status.Show($"インデントを変えられませんでした：{error}");
    }

    private void Toggle(string name, bool current, Action<bool> set)
    {
        set(!current);
        _status.Show($"{name}：{(!current ? "オン" : "オフ")}（設定にも保存しました）");
    }
}
