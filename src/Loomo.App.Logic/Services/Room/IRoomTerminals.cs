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

    /// <summary>そのタブを前に出す（タブの中へ焦点を移す）。</summary>
    void Activate(Guid tabId);

    /// <summary><paramref name="directory"/> を場所にした新しいタブを開いて前に出す（ターミナルのペインを出す）。
    /// 名前を渡すとタブの見出しになる。シェルが起きる前に返るので、打ち込むなら <see cref="TerminalPrompt.WaitForFirstAsync"/> を待つ。</summary>
    TerminalTab OpenAt(string directory, string? name = null);

    /// <summary>エクスプローラーの「ターミナルでここへ」と同じ道：前に出ているタブの場所をそこへ移す（ファイルならパスを入力するだけ）。</summary>
    void SetLocation(TerminalSetRequest request);
}
