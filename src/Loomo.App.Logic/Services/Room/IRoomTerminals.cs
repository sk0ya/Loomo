namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のターミナルのタブ（窓口）。人が見ているターミナルなので、機能は勝手に打ち込まない（AGENTS.md）。実体は ShellWindow。</summary>
internal interface IRoomTerminals
{
    /// <summary>いまのワークスペースのタブ（並び順）。</summary>
    IReadOnlyList<TerminalTab> Tabs { get; }

    /// <summary>前に出ているタブ。</summary>
    TerminalTab? ActiveTab { get; }

    /// <summary>新しいタブを開いて前に出す（<see cref="ActiveTab"/> がそのタブになる）。</summary>
    void NewTab();
}
