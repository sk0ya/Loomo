namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 「Claude Code に頼む」の入力欄の下に「＋」で並べる決まった頼みごと（§24.114）。押すと欄に入り、書き足してから送る。
/// 聞くだけ・確かめるだけのものは「まだ変えないで」を添える（質問のつもりで勝手に直されないように）。
/// </summary>
/// <param name="Label">メニューに出す名前。</param>
/// <param name="Note">Claude Code の入力欄へ <c>@参照</c> に続けて打つ文。</param>
public sealed record DiffClaudeRequest(string Label, string Note)
{
    public static IReadOnlyList<DiffClaudeRequest> Presets { get; } =
    [
        new("理由を聞く", "この変更の理由を説明して。ファイルはまだ変えないで。"),
        new("元に戻す", "この変更を元に戻して。"),
        new("簡単にする", "この部分をもっと簡単にして。"),
        new("見落としを探す", "この変更にバグや見落としがないか確かめて。直す前に、何が問題かを先に教えて。"),
        new("ほかの場所も直す", "同じ直しが要る場所がほかにもないか探して、あれば直して。"),
    ];
}
