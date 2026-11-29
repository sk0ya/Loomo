namespace sk0ya.Loomo.App.Services;

/// <summary>部屋の Diff ペイン（窓口）。比べたいものを渡すと Diff ペインに出す。実体は ShellWindow。</summary>
internal interface IRoomDiff
{
    /// <param name="takeFocus">false なら出すだけで、人の手元の焦点を動かさない。</param>
    void Show(DiffOpenTarget target, bool takeFocus = true);

    /// <summary>ファイル同士（フォルダー同士）、またはファイルとクリップボードを比べる。2 ファイルなら右（新側）を比較の出どころにする。</summary>
    void CompareFiles(FileCompareRequest request);
}
