namespace sk0ya.Loomo.App.Services;

/// <summary>
/// コマンドパレット（部屋全体の操作統一）の1コマンド。カテゴリ＋名前で検索され、
/// 選択されると <see cref="Execute"/> が走る。一覧の構築は ShellWindow が担う。
/// </summary>
public sealed record PaletteCommand(string Category, string Title, Action Execute, string? Shortcut = null, string? Id = null)
{
    /// <summary>検索対象のテキスト（カテゴリも含めて引っかける）。</summary>
    public string SearchText => $"{Category} {Title}";

    /// <summary>英語でも引けるようにする語（例: 「ドキュメントを整形」に format）。題名が日本語だけだと、
    /// VS Code などの手癖で「format」「rename」と打っても1件も当たらなかった。既定は <see cref="Id"/> を
    /// 語に割ったもの（<c>editor.csharp.format</c> → <c>editor format</c>）。絞り込みでは部分一致だけに使い、
    /// 飛び石一致には使わない（英語の長い語へ飛び石で当たると、どの行にも引っかかって一覧が濁る）。</summary>
    public string Keywords { get; init; } = PaletteKeywords.FromId(Id);

    /// <summary>一覧で <see cref="Title"/> 内の一致箇所を強調するための語（現在の素のクエリ）。
    /// 表示直前に ShellWindow がまとめて設定する。null／空なら強調なし。</summary>
    public string? TitleMatch { get; set; }

    /// <summary>ナビゲーション項目（ファイル／テキスト／シンボル／行）が指す場所。
    /// null＝ふつうのコマンド（プレビューを出さない）。</summary>
    public PaletteTarget? Target { get; init; }

    /// <summary>行の右端に添える短い状態（例: 最近のコマンドの成否 ✓／✗ 1）。null ならショートカットを出す。</summary>
    public string? Badge { get; init; }

    /// <summary>右の欄に出す説明。null なら既定（ショートカットと「Enter で実行」）。</summary>
    public string? Detail { get; init; }

    /// <summary>絞り込みを名前（<see cref="Title"/>）だけで行う。ファイル構造のようにカテゴリが種類名
    /// （method／property…）の一覧で、「me」が全メソッドに当たらないようにする。</summary>
    public bool MatchTitleOnly { get; init; }

    /// <summary>行の右端の文字（状態があればそれ、無ければショートカット）。</summary>
    public string? RightText => Badge ?? Shortcut;

    /// <summary>
    /// 等価性は<b>参照</b>で判定する（record の既定の値比較を使わない）。一覧の行はそれ自体が1つの選択肢で、
    /// 値が同じでも別の行は別物——しかも <see cref="TitleMatch"/> は打鍵のたびに書き換わる。値比較のままだと
    /// ハッシュが打鍵ごとに変わり、ListBox の選択管理（ハッシュで引く辞書）が選んでいた行を見失って
    /// 「同じキーが既にある」で落ちた（ファイル構造の一覧を絞り込んで Enter したときに発生）。
    /// </summary>
    public bool Equals(PaletteCommand? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);
}

/// <summary>ナビゲーション項目が指す場所。プレビュー（開かずに中身を見る）と確定ジャンプの
/// 両方がこれ1つを見るので、「一覧で見えていた場所」と「Enter で飛ぶ場所」がズレない。
/// <paramref name="Line"/>／<paramref name="Column"/> は1始まり。0＝行を指定しない
/// （ファイル名で選んだだけ＝先頭から見せる・開いたタブのキャレットは動かさない）。</summary>
public sealed record PaletteTarget(string FullPath, int Line = 0, int Column = 0, string? Highlight = null);

/// <summary>コマンドの ID を、パレットで引ける英語の語へ割る。</summary>
public static class PaletteKeywords
{
    /// <summary><c>pane.layout.rotateClockwise</c> → <c>pane layout rotate clockwise</c>。
    /// <c>csharp</c> は ID の名残（C# の IDE から生まれた言語共通の操作）なので語にしない。</summary>
    public static string FromId(string? id)
    {
        if (string.IsNullOrEmpty(id))
            return "";
        var words = new List<string>();
        foreach (var part in id.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "csharp")
                continue;
            var start = 0;
            for (var i = 1; i <= part.Length; i++)
            {
                if (i == part.Length || (char.IsUpper(part[i]) && !char.IsUpper(part[i - 1])) || (char.IsDigit(part[i]) && !char.IsDigit(part[i - 1])))
                {
                    words.Add(part[start..i].ToLowerInvariant());
                    start = i;
                }
            }
        }
        return string.Join(' ', words);
    }
}
