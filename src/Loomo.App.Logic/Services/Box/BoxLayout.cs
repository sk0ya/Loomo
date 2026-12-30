namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 箱の中の部屋の並びの規則（画面に依存しない）。タブの順、選んでいる部屋、左右に並べた 1 組を持つ。
/// <para>並びは「組」：組に入っていない部屋を選ぶとその部屋だけが映り、組のどちらかを選ぶと並びに戻る（部屋の中のタブのタイル表示と同じ）。</para>
/// </summary>
internal sealed class BoxLayout<T> where T : class
{
    private readonly List<T> _rooms = [];
    private readonly List<T> _recent = [];   // 末尾がいちばん新しい

    public IReadOnlyList<T> Rooms => _rooms;
    public T? Active { get; private set; }
    public (T Left, T Right)? Pair { get; private set; }

    /// <summary>いま映す部屋（左から）。</summary>
    public IReadOnlyList<T> Shown => Active is not { } active ? []
        : Pair is { } pair && (pair.Left == active || pair.Right == active) ? [pair.Left, pair.Right]
        : [active];

    public bool IsPaired(T room) => Pair is { } pair && (pair.Left == room || pair.Right == room);

    public void Add(T room)
    {
        if (!_rooms.Contains(room))
            _rooms.Add(room);
    }

    public void Select(T room)
    {
        if (!_rooms.Contains(room))
            return;
        Active = room;
        _recent.Remove(room);
        _recent.Add(room);
    }

    /// <summary>その部屋を右に並べる。左はいま見ている部屋（並びを出していればその左。自分自身なら、その前に見ていた部屋）。
    /// 並べる相手が居なければ false。</summary>
    public bool TileRight(T room)
    {
        if (!_rooms.Contains(room))
            return false;
        var left = Pair is { } pair && Shown.Count == 2 ? pair.Left == room ? pair.Right : pair.Left : Active;
        if (left == room)
            left = _recent.LastOrDefault(r => r != room) ?? _rooms.FirstOrDefault(r => r != room);
        if (left is null)
            return false;
        Pair = (left, room);
        Select(room);
        return true;
    }

    /// <summary>その部屋を左に並べる。右に来る部屋の決め方は <see cref="TileRight"/> と同じ。</summary>
    public bool TileLeft(T room)
    {
        var partner = Pair is { } pair && Shown.Count == 2 && pair.Left != room ? pair.Right == room ? pair.Left : pair.Right : null;
        if (!TileRight(room))
            return false;
        Pair = (room, partner ?? Pair!.Value.Left);
        return true;
    }

    /// <summary>タブの順を変える。動かなければ false。</summary>
    public bool Move(T room, int index)
    {
        var at = _rooms.IndexOf(room);
        index = Math.Clamp(index, 0, Math.Max(0, _rooms.Count - 1));
        if (at < 0 || at == index)
            return false;
        _rooms.RemoveAt(at);
        _rooms.Insert(index, room);
        return true;
    }

    public void Untile() => Pair = null;

    /// <summary>保存しておいた組へ戻す。</summary>
    public void RestorePair(T left, T right)
    {
        if (left != right && _rooms.Contains(left) && _rooms.Contains(right))
            Pair = (left, right);
    }

    /// <summary>閉じた。選んでいた部屋なら、並びの相方・直前に見ていた部屋・隣の順に移る。</summary>
    public void Remove(T room)
    {
        var at = _rooms.IndexOf(room);
        if (at < 0)
            return;
        var partner = Pair is { } pair && IsPaired(room) ? pair.Left == room ? pair.Right : pair.Left : null;
        _rooms.RemoveAt(at);
        _recent.Remove(room);
        if (partner is not null)
            Pair = null;
        if (Active != room)
            return;
        Active = null;
        if ((partner ?? _recent.LastOrDefault() ?? _rooms.ElementAtOrDefault(Math.Min(at, _rooms.Count - 1))) is { } next)
            Select(next);
    }

    /// <summary>タブの並びで隣の部屋（端まで行ったら反対側へ）。1 つしか無ければ null。</summary>
    public T? Neighbour(int step)
    {
        if (Active is not { } active || _rooms.Count < 2)
            return null;
        return _rooms[((_rooms.IndexOf(active) + step) % _rooms.Count + _rooms.Count) % _rooms.Count];
    }
}
