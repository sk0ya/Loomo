namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のエディタの窓口に、エディタのペインの分割（窓）を足したもの。実体は ShellWindow。
/// 分割は部屋の配置（Layout）の型なので、領域の部品が見る <see cref="IRoomEditors"/> には載せず、
/// 分割を扱う部屋の機能（Vim の窓コマンド・意味の選択・タブの棚）だけがこちらを受け取る。</summary>
internal interface IRoomEditorViews : IRoomEditors
{
    /// <summary>エディタのペインの分割（窓）。まだ作っていなければ null。</summary>
    PaneSplitView? Views { get; }
}
