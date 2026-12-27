namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ハーネスペインが、見えるターミナルの新しいタブで Claude Code を起こす口（§37.5）。</summary>
public interface IHarnessClaude
{
    /// <summary>新しいタブで Claude Code を起こし、頼みごとを渡す。起こせなければ null（理由は知らせてある）。</summary>
    /// <param name="prompt">1 行。長い中身はファイルに書いて、そのパスを渡す。</param>
    /// <param name="exchangeDirectory">依頼と結果の置き場（ここだけは聞かずに読み書きしてよい）。</param>
    Task<Guid?> StartAsync(string directory, string prompt, string exchangeDirectory);

    /// <summary>そのタブの Claude Code がもう動いていないと言い切れるか（別の部屋のタブなど、分からないときは false）。</summary>
    bool HasStopped(Guid tabId);

    /// <summary>そのタブを前に出す。</summary>
    void Show(Guid tabId);
}
