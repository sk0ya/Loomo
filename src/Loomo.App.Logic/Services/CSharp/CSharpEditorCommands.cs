using Editor.Core.Lsp;
using sk0ya.Loomo.CSharp.Editor;
using sk0ya.Loomo.CSharp.Refactoring;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// C# 固有の操作（§32・§35・§36）の振り分け。右クリック・コマンドパレット・キーボードは <see cref="CSharpEditorCommandCatalog"/> の
/// 同じ ID からここへ入る。中身は <see cref="CSharpEditorRefactoringCoordinator"/>（書き換え・生成）・<see cref="CSharpStructuralEditing"/>
/// （構文木を単位にした編集）・エディタの LSP 操作で、ここは「どれへ渡すか」と結果の知らせだけ。
/// </summary>
/// <param name="refactoring">書き換え・生成の係（初めて要るときに作る）。</param>
/// <param name="changeSignature">シグネチャの変更（ダイアログで新しい形を訊いて当てる・§32.5）。</param>
internal sealed class CSharpEditorCommands(
    Func<CSharpEditorRefactoringCoordinator> refactoring,
    Func<MethodSignature, Task> changeSignature,
    IRoomEditors editors,
    IRoomStatus status)
{
    private CSharpEditorRefactoringCoordinator Refactoring => refactoring();

    /// <summary>非同期コマンドの例外を状態行へ渡し、ディスパッチャ上の未処理例外を防ぐ。</summary>
    private async void Run(string commandId, Func<Task> operation)
        => await CSharpCommandOperationController.RunAsync(commandId, operation, status.Show);

    /// <summary>現在のC#エディタを返す。右クリックから呼ばれた場合は呼び出し元を優先する。</summary>
    public VimEditorControl? ActiveEditor(VimEditorControl? requested = null)
    {
        var control = requested ?? editors.ActiveTab?.Control;
        return control?.FilePath is { Length: > 0 } path &&
               string.Equals(System.IO.Path.GetExtension(path), ".cs", StringComparison.OrdinalIgnoreCase)
            ? control
            : null;
    }

    /// <summary>
    /// C#固有操作の唯一の結線。右クリック、コマンドパレット、キーボードは
    /// CSharpEditorCommandCatalogの同じIDからここへ入る。
    /// </summary>
    public void Execute(string id, VimEditorControl? requested = null)
    {
        if (ActiveEditor(requested) is not { } control)
        {
            // 言語共通の操作は C# 以外のエディタでもそのまま Editor の LSP 操作へ（§36）。
            if (CSharpEditorCommandDispatchPolicy.IsLanguageNeutral(id) &&
                (requested ?? editors.ActiveTab?.Control) is { FilePath.Length: > 0 } other)
                RunLanguageNeutral(id, other);
            return;
        }

        if (CSharpEditorCommandDispatchPolicy.TryGetCodeGenerationKind(id, out var generationKind))
        {
            Run(CSharpEditorResultMapper.CommandIdFor(generationKind), () => Refactoring.RunCSharpCodeGenerationAsync(control, generationKind));
            return;
        }
        if (CSharpEditorCommandDispatchPolicy.NativeEditorCommandFor(id) is { } nativeCommand)
        {
            control.ExecuteCommand(nativeCommand);
            return;
        }
        if (TryRunStructuralEdit(id, control))
            return;

        switch (id)
        {
            case CSharpEditorCommandCatalog.ChangeSignature:
                Run(id, () => RunChangeSignatureAsync(control));
                break;
            case CSharpEditorCommandCatalog.GoToDefinition:
            case CSharpEditorCommandCatalog.PeekDefinition:
            case CSharpEditorCommandCatalog.GoToImplementation:
            case CSharpEditorCommandCatalog.GoToTypeDefinition:
            case CSharpEditorCommandCatalog.GoToDeclaration:
            case CSharpEditorCommandCatalog.FindReferences:
                RunLanguageNeutral(id, control);
                break;
            case CSharpEditorCommandCatalog.OrganizeUsings:
                Run(id, () => Refactoring.RunCSharpOrganizeUsingsAsync(control));
                break;
            case CSharpEditorCommandCatalog.Cleanup:
                Run(id, () => Refactoring.RunCSharpCleanupAsync(control));
                break;
            case CSharpEditorCommandCatalog.CleanupReformat:
                Run(id, () => Refactoring.RunCSharpCleanupAsync(
                    control, profile: sk0ya.Loomo.CSharp.Refactoring.CSharpCleanupProfile.Reformat));
                break;
            case CSharpEditorCommandCatalog.CleanupChangedLines:
                Run(id, () => Refactoring.RunCSharpCleanupAsync(
                    control, changedLinesOnly: true));
                break;
            case CSharpEditorCommandCatalog.ExtractMethod:
                Run(id, () => Refactoring.RunCSharpExtractMethodAsync(control));
                break;
            case CSharpEditorCommandCatalog.ExtractInterface:
                Run(id, () => Refactoring.RunCSharpExtractInterfaceAsync(control));
                break;
            case CSharpEditorCommandCatalog.ExtractClass:
                Run(id, () => Refactoring.RunCSharpExtractClassAsync(control));
                break;
            case CSharpEditorCommandCatalog.PullUp:
                Run(id, () => Refactoring.RunCSharpPullUpAsync(control));
                break;
            case CSharpEditorCommandCatalog.PushDown:
                Run(id, () => Refactoring.RunCSharpPushDownAsync(control));
                break;
            case CSharpEditorCommandCatalog.IntroduceParameter:
                Run(id, () => Refactoring.RunCSharpIntroduceParameterAsync(control));
                break;
            case CSharpEditorCommandCatalog.IntroduceVariable:
                Run(id, () => Refactoring.RunCSharpIntroduceVariableAsync(control));
                break;
            case CSharpEditorCommandCatalog.IntroduceProperty:
                Run(id, () => Refactoring.RunCSharpIntroducePropertyAsync(control));
                break;
            case CSharpEditorCommandCatalog.ExtractConstant:
                Run(id, () => Refactoring.RunCSharpExtractConstantAsync(control));
                break;
            case CSharpEditorCommandCatalog.InlineVariable:
                Run(id, () => Refactoring.RunCSharpInlineVariableAsync(control));
                break;
            case CSharpEditorCommandCatalog.InlineMethod:
                Run(id, () => Refactoring.RunCSharpInlineMethodAsync(control));
                break;
            case CSharpEditorCommandCatalog.SafeDelete:
                Run(id, () => Refactoring.RunCSharpSafeDeleteAsync(control));
                break;
            case CSharpEditorCommandCatalog.EncapsulateField:
                Run(id, () => Refactoring.RunCSharpEncapsulateFieldAsync(control));
                break;
            case CSharpEditorCommandCatalog.ExtractField:
                Run(id, () => Refactoring.RunCSharpExtractFieldAsync(control));
                break;
            case CSharpEditorCommandCatalog.MoveTypeToFile:
                Run(id, () => Refactoring.RunCSharpMoveTypeToFileAsync(control));
                break;
            case CSharpEditorCommandCatalog.GenerateNullGuards:
                Run(id, () => Refactoring.RunCSharpNullGuardGenerationAsync(control));
                break;
            case CSharpEditorCommandCatalog.GenerateJsonTypes:
                Refactoring.RunCSharpJsonGeneration(control);
                break;
        }
    }

    /// <summary>言語サーバー汎用の操作（定義・参照・名前変更・整形・Quick Fix）。C# でもそれ以外でも同じ入口。</summary>
    public static void RunLanguageNeutral(string id, VimEditorControl control)
    {
        if (CSharpEditorCommandDispatchPolicy.NativeEditorCommandFor(id) is { } nativeCommand)
        {
            control.ExecuteCommand(nativeCommand);
            return;
        }
        _ = id switch
        {
            CSharpEditorCommandCatalog.GoToDefinition => control.GoToDefinitionAsync(),
            CSharpEditorCommandCatalog.PeekDefinition => control.PeekDefinitionAsync(),
            CSharpEditorCommandCatalog.GoToImplementation => control.GoToImplementationAsync(),
            CSharpEditorCommandCatalog.GoToTypeDefinition => control.GoToTypeDefinitionAsync(),
            CSharpEditorCommandCatalog.GoToDeclaration => control.GoToDeclarationAsync(),
            CSharpEditorCommandCatalog.FindReferences => control.FindReferencesAsync(),
            _ => Task.CompletedTask,
        };
    }

    private async Task RunChangeSignatureAsync(VimEditorControl control)
    {
        if (control.FilePath is not { Length: > 0 } path)
            return;

        var signature = await RefactoringRequestController.FindChangeableSignatureAsync(
            path, control.Text, control.Caret.Line, control.Caret.Column);
        if (signature is null)
        {
            status.Show("シグネチャを変更できるメソッドまたはコンストラクターがありません。");
            return;
        }

        await changeSignature(signature);
    }

    /// <summary>構造編集のコマンドなら実行して true。<see cref="Execute"/> から呼ぶ。</summary>
    private bool TryRunStructuralEdit(string id, VimEditorControl control)
    {
        Func<string, LspRange?, LspPosition, StructuralEditResult>? compute = id switch
        {
            CSharpEditorCommandCatalog.MoveStatementUp => (text, selection, caret) =>
                CSharpStructuralEditing.Move(text, selection, caret, StructuralListKind.Lines, forward: false),
            CSharpEditorCommandCatalog.MoveStatementDown => (text, selection, caret) =>
                CSharpStructuralEditing.Move(text, selection, caret, StructuralListKind.Lines, forward: true),
            CSharpEditorCommandCatalog.MoveElementLeft => (text, selection, caret) =>
                CSharpStructuralEditing.Move(text, selection, caret, StructuralListKind.Separated, forward: false),
            CSharpEditorCommandCatalog.MoveElementRight => (text, selection, caret) =>
                CSharpStructuralEditing.Move(text, selection, caret, StructuralListKind.Separated, forward: true),
            CSharpEditorCommandCatalog.DeleteSyntaxNode => CSharpStructuralEditing.Delete,
            _ => null,
        };
        if (compute is null) return false;

        var caret = new LspPosition(control.Caret.Line, control.Caret.Column);
        var result = compute(control.Text, LiveSelection(control, caret), caret);
        if (result.Edits is not { } edits || result.Selection is not { } moved)
        {
            status.Show(result.Error ?? "構文要素を編集できませんでした。");
            return true;
        }

        // 同期で計算して同期で適用するので、間に本文が動くことはない（版の照合は不要）。
        if (!control.TryApplyLspTextEdits(edits, expectedVersion: null, out var error))
        {
            status.Show($"構文要素を編集できませんでした: {error}");
            return true;
        }

        // 動かした要素を選択したままにして、続けて押せば同じ要素がさらに動くようにする。
        if (moved.Start == moved.End)
            control.NavigateTo(moved.Start.Line, moved.Start.Character);
        else
            control.SelectRange(moved.Start.Line, moved.Start.Character, moved.End.Line, moved.End.Character);
        status.Show(result.Summary ?? "");
        return true;
    }

    /// <summary>対象に使ってよい選択。<c>SelectRange</c> で付けた選択は Normal モードのまま残り、
    /// 別の場所をクリックしても消えない（キャレットだけが動く）。キャレットが選択の外（両端を含めて）に
    /// 出ていれば利用者が自分で動かしたとみなして選択を捨て、キャレット位置で掴む。端ちょうどで比べないのは、
    /// エディタが選択を「終端を含む」形で持つので、利用者が作った選択ではキャレットが LSP の終端と1桁ずれうるため。
    /// 実機で、動かした文の選択が残ったまま引数をクリックして左右移動すると「動かせる要素が無い」に
    /// なっていた。</summary>
    private static LspRange? LiveSelection(VimEditorControl control, LspPosition caret)
    {
        if (!control.HasSelection || control.SelectionAsLspRange() is not { } selection) return null;
        return Compare(selection.Start, caret) <= 0 && Compare(caret, selection.End) <= 0 ? selection : null;

        static int Compare(LspPosition a, LspPosition b)
            => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Character.CompareTo(b.Character);
    }
}
