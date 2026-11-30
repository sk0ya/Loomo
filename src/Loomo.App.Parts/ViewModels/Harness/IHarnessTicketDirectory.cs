using sk0ya.Loomo.Core.Harness;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// チケットの題と画面 URL を引く口（§37.3.2）。ハーネスは記録だけから決まる（問い合わせない）ので、題は
/// 既に読み込んである一覧から引けたときだけ添える。実装は Work Items（Azure DevOps）。
/// </summary>
public interface IHarnessTicketDirectory
{
    string? TitleOf(HarnessTicketRef ticket);
    string? UrlOf(HarnessTicketRef ticket);

    /// <summary>引ける題が変わった（一覧を読み込んだ）。UI スレッドで上がる。</summary>
    event EventHandler? TicketsChanged;
}
