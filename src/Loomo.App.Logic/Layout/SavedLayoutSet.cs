using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Layout;

/// <summary>
/// 分割表示の保存配置（自由タイル配置に名前を付けたもの）。ワークスペース毎に持ち、タイトルバーのビュー・スイッチャーから切り替える。
/// 巡回（Ctrl+T）で未保存の変更は単一のスクラッチ枠へ退避する。巡回の純ロジックは <see cref="LayoutCycleLogic"/>。
/// </summary>
public sealed class SavedLayoutSet
{
    /// <summary>保存済みの配置に一致していないときのラベル。ヘッダー向けの言い回しへ差し替えるので、判定はこの定数と突き合わせる。</summary>
    public const string UnsavedLabel = "（未保存）";

    public List<SavedLayout> Layouts { get; } = new();
    public PaneNodeSnapshot? Scratch { get; private set; }
    public int ActiveIndex { get; private set; } = -1;
    public bool IsDirty { get; private set; }

    /// <summary>ワークスペースの保存から読む。1 枚も無ければ既定の配置を置く。</summary>
    public void Load(IEnumerable<SavedLayout> layouts, PaneNodeSnapshot? scratch, int activeIndex, bool dirty)
    {
        Layouts.Clear();
        Layouts.AddRange(layouts);
        if (Layouts.Count == 0)
            Layouts.AddRange(SavedLayout.Defaults());
        Scratch = scratch;
        ActiveIndex = activeIndex;
        IsDirty = dirty;
    }

    /// <summary>いまの配置の名前（保存したものと違えば「（未保存）」）。</summary>
    public string CurrentLabel()
        => !IsDirty && ActiveIndex >= 0 && ActiveIndex < Layouts.Count ? Layouts[ActiveIndex].Name : UnsavedLabel;

    /// <summary>配置を手で変えた。変わった（いままで未保存でなかった）なら true。</summary>
    public bool MarkDirty()
    {
        if (IsDirty)
            return false;
        IsDirty = true;
        return true;
    }

    /// <summary>次／前の配置へ巡る。いまの配置（<paramref name="current"/>）が未保存ならスクラッチへ退避する。
    /// 行き先があればその配置（スクラッチなら null の番号 -1）を返す。</summary>
    public (bool ShouldLoad, PaneNodeSnapshot? Tree) Cycle(PaneNodeSnapshot? current, int direction)
    {
        var transition = LayoutCycleLogic.Advance(Layouts, ActiveIndex, IsDirty, Scratch, current, direction);
        ActiveIndex = transition.ActiveIndex;
        IsDirty = transition.IsDirty;
        Scratch = transition.ScratchLayout;
        return transition.ShouldLoad ? (true, Select(transition.NextIndex)) : (false, null);
    }

    /// <summary>その番号の配置を選ぶ（-1 はスクラッチ）。読む配置を返す。</summary>
    public PaneNodeSnapshot? Select(int index)
    {
        var snapshot = index < 0 ? Scratch : index < Layouts.Count ? Layouts[index].Tree : null;
        ActiveIndex = index;
        IsDirty = false;
        return snapshot;
    }

    /// <summary>いまの配置に名前を付けて保存する（同じ名前は上書き）。</summary>
    public void Save(string name, PaneNodeSnapshot current)
    {
        ActiveIndex = LayoutCycleLogic.Save(Layouts, name, current);
        IsDirty = false;
    }

    /// <summary>その配置を消す。消せたら true。</summary>
    public bool Delete(int index)
    {
        if (!LayoutCycleLogic.TryDelete(Layouts, index, ActiveIndex, out var nextActiveIndex))
            return false;
        ActiveIndex = nextActiveIndex;
        return true;
    }
}
