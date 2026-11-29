namespace sk0ya.Loomo.App.Services;

/// <summary>部屋の窓そのもの（窓口）。確認ダイアログの親と、人の注意を引く手段。実体は ShellWindow。</summary>
internal interface IRoomWindow
{
    /// <summary>確認ダイアログを載せる親。</summary>
    Window Window { get; }

    /// <summary>人がいまこの窓を前に出しているか。</summary>
    bool IsActive { get; }

    /// <summary>窓が前に出るまでタスクバーを点滅させる（裏で終わった仕事を知らせる）。</summary>
    void FlashUntilForeground();
}
