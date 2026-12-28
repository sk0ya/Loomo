namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のターミナルのタブ（窓口）。人が見ているターミナルなので、機能は勝手に打ち込まない（AGENTS.md）。実体は ShellWindow。</summary>
internal interface IRoomTerminals
{
    /// <summary>いまのワークスペースのタブ（並び順）。</summary>
    IReadOnlyList<TerminalTab> Tabs { get; }

    /// <summary>別ウィンドウへ移したタブも含めた、いまのワークスペースのタブ。ID から引く・まだ開いているかを見るときはこちら
    /// （<see cref="Tabs"/> で見ると、別ウィンドウのタブを「閉じられた」と取り違える）。</summary>
    IEnumerable<TerminalTab> AllTabs { get; }

    /// <summary>別ウィンドウへ移したタブか。</summary>
    bool IsDetached(Guid tabId);

    /// <summary>別ウィンドウへ移したタブが、その窓で見えているか。</summary>
    /// <param name="windowActive">その窓が前面に居ることまで求める。</param>
    bool IsDetachedShown(Guid tabId, bool windowActive = false);

    /// <summary>前に出ているタブ。</summary>
    TerminalTab? ActiveTab { get; }

    /// <summary>そのタブがターミナルペインの中に立っているか（分割していれば複数・ペイン自体が出ているかは問わない）。</summary>
    bool IsShown(Guid tabId);

    /// <summary>新しいタブを開いて前に出す（<see cref="ActiveTab"/> がそのタブになる）。</summary>
    void NewTab();

    /// <summary>そのタブを前に出す（タブの中へ焦点を移す）。</summary>
    /// <param name="focus">false なら前に出すだけで、タブの中へ焦点は移さない。</param>
    void Activate(Guid tabId, bool focus = true);

    /// <summary>ターミナルのペインを出してそのタブを前に出し、焦点を移す（知らせ・一覧から「そのタブへ」）。別ウィンドウに居るならその窓を前に出す。閉じられていれば何もしない。</summary>
    void GoTo(Guid tabId);

    /// <summary>前に出ているタブのプロンプトへ打ち込む（Enter は送らない・§24.3）。複数行はエディタの新しいタブで開く。</summary>
    void SendToPrompt(string command);

    /// <summary>そのタブを閉じる。</summary>
    Task CloseAsync(Guid tabId);

    /// <summary><paramref name="directory"/> を場所にした新しいタブを開いて前に出す（ターミナルのペインを出す）。
    /// 名前を渡すとタブの見出しになる。シェルが起きる前に返るので、打ち込むなら <see cref="TerminalPrompt.WaitForFirstAsync"/> を待つ。</summary>
    /// <param name="header">名前を付けないときの、シェルのタイトルが届くまでの仮の見出し。</param>
    TerminalTab OpenAt(string directory, string? name = null, string? header = null);

    /// <summary><paramref name="directory"/> を場所にした新しいタブを、前に出さずに起こす（出ているタブが 1 つも無ければ出す）。
    /// ペインが出ていないときは呼ばない（置き場が見た目の木に無くシェルが起きない）。</summary>
    TerminalTab OpenInBackground(string directory, string? name);

    /// <summary>シェルが付いているタブ（どのワークスペースのものも）。どのスレッドから読んでもよい。</summary>
    IEnumerable<Guid> ShellTabIds { get; }

    /// <summary>そのタブのシェルのプロセス ID（分からなければ null）。どのスレッドから読んでもよい。</summary>
    int? ShellProcessId(Guid tabId);

    /// <summary>エクスプローラーの「ターミナルでここへ」と同じ道：前に出ているタブの場所をそこへ移す（ファイルならパスを入力するだけ）。</summary>
    void SetLocation(TerminalSetRequest request);
}
