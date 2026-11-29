namespace sk0ya.Loomo.App.Services;

/// <summary>部屋の Diff ペイン（窓口）。比べたいものを渡すと Diff ペインに出す。実体は ShellWindow。</summary>
internal interface IRoomDiff
{
    /// <param name="takeFocus">false なら出すだけで、人の手元の焦点を動かさない。</param>
    void Show(DiffOpenTarget target, bool takeFocus = true);
}
