namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Diff の本文の右クリック「Claude Code（…）に頼む ▸」に並べる決まった頼みごと（§24.114）。押せばすぐ送る。
/// 聞くだけ・確かめるだけのものは「まだ変えないで」を添える（質問のつもりで勝手に直されないように）。
/// </summary>
/// <param name="Label">メニューに出す名前。</param>
/// <param name="Note">Claude Code の入力欄へ <c>@参照</c> に続けて打つ文。</param>
public sealed record DiffClaudeRequest(string Label, string Note)
{
    public static IReadOnlyList<DiffClaudeRequest> Presets { get; } =
    [
        new("なぜこう変えたか聞く", "この変更の理由を説明して。ファイルはまだ変えないで。"),
        new("元に戻してもらう", "この変更を元に戻して。"),
        new("もっと簡単にしてもらう", "この部分をもっと簡単にして。"),
        new("バグや見落としがないか見てもらう", "この変更にバグや見落としがないか確かめて。直す前に、何が問題かを先に教えて。"),
        new("同じ直しをほかの場所にも", "同じ直しが要る場所がほかにもないか探して、あれば直して。"),
    ];
}
