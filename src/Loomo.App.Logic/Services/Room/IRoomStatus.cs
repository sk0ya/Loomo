namespace sk0ya.Loomo.App.Services;

/// <summary>部屋の状態の一言（窓口）。エディタの共有ステータス行に、操作の結果や「できなかった理由」を出す。実体は ShellWindow。</summary>
internal interface IRoomStatus
{
    void Show(string message);
}
