using System.Text.Json;

namespace sk0ya.Loomo.App.Services;

/// <summary>箱（Loomo.App の窓）と部屋（Loomo.Room のプロセス）のあいだの頼みの名前。
/// 運ぶのは中継（<see cref="InstanceRelay"/>）と同じ名前付きパイプで、中身は <c>Payload</c> の JSON か短い文字列。</summary>
internal static class BoxOps
{
    // ── 部屋 → 箱
    /// <summary>窓を出す前に、置く場所を聞く。答えは <see cref="RoomPlace"/>。</summary>
    public const string Place = "box.place";
    /// <summary>帯に出すこと（<see cref="RoomReport"/>）が変わった。</summary>
    public const string Report = "box.report";
    /// <summary>設定を開く。中身はカテゴリの名前か、<see cref="Keyboard"/>（続けて「:コマンドの題」で行まで）。</summary>
    public const string Settings = "box.settings";
    /// <summary>箱の窓と部屋の並びへの操作（<see cref="BoxCommand"/>）。</summary>
    public const string Command = "box.command";
    /// <summary>ペインの全画面（F11）を始めた・終えた（部屋の PID:on / PID:off）。そのあいだ箱はその部屋を動かさない。</summary>
    public const string Fullscreen = "box.fullscreen";
    /// <summary>タスクバーを点滅させる。</summary>
    public const string Flash = "box.flash";
    /// <summary>新しい版へ入れ替えてよいか、開いている部屋ぜんぶに聞く。答えの <c>Payload</c> が止める理由（無ければ null）。</summary>
    public const string Blocker = "box.blocker";

    // ── 箱 → 部屋
    /// <summary>帯のボタンの下にメニューを開く。中身は <see cref="RoomMenu"/>。</summary>
    public const string Menu = "room.menu";
    /// <summary>ほかの部屋が開いているワークスペース（ID の並び）。部屋はそれを 2 つ目として開かない。</summary>
    public const string Others = "room.others";
    /// <summary>この部屋のまま別のワークスペースへ切り替える（フォルダーのパス）。</summary>
    public const string Workspace = "room.workspace";
    /// <summary>この部屋のワークスペースを一覧から削除する（確認は部屋が出す）。</summary>
    public const string RemoveWorkspace = "room.removeWorkspace";
    /// <summary>この部屋のワークスペースからフォルダーを外す（パス）。</summary>
    public const string RemoveFolder = "room.removeFolder";
    /// <summary>全モニタへの最大化を始めた・終えた（on / off）。部屋はペインをモニタごとに分ける。</summary>
    public const string Span = "room.span";
    /// <summary>導入コマンドを見えるターミナルで走らせる。部屋は、カタログにあるコマンドだけを受ける。</summary>
    public const string Install = "room.install";
    /// <summary>言語サーバーの様子を聞く。</summary>
    public const string LspStatus = "room.lspStatus";
    /// <summary>言語サーバーを起こし直す（実行ファイル名）。</summary>
    public const string LspRestart = "room.lspRestart";
    /// <summary>入れ替えを止める理由を聞く。</summary>
    public const string RoomBlocker = "room.blocker";
    /// <summary>ソースの更新を見る役をこの部屋に任せる（開いている部屋のうち 1 つだけ）。</summary>
    public const string Lead = "room.lead";
    /// <summary>箱の設定画面から出た知らせを、部屋の知らせとして出す。</summary>
    public const string Notify = "room.notify";

    public const string Keyboard = "Keyboard";

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, InstanceRelay.Json);

    public static T? Read<T>(string? json) where T : class
        => json is null ? null : JsonSerializer.Deserialize<T>(json, InstanceRelay.Json);
}

/// <summary>箱の窓と部屋の並びへの操作の名前（部屋のキー割り当て・パレットから）。</summary>
internal static class BoxCommand
{
    public const string Move = "move", ToggleMaximize = "maximize", Minimize = "minimize", CloseBox = "closeAll";
    public const string NewRoom = "new", NextRoom = "next", PreviousRoom = "previous", TileRoom = "tile", CloseRoom = "close";
}

/// <summary>部屋の窓を置く場所（物理ピクセル）。</summary>
/// <param name="Shown">いま前に出す部屋か。false なら、焦点を奪わずに画面の外で支度だけする。</param>
internal sealed record RoomPlace(int Left, int Top, int Width, int Height, bool Shown);

/// <summary>帯の「分割」の下に開くメニュー。<paramref name="X"/>・<paramref name="Y"/> はボタンの右下の画面上の位置（物理ピクセル）。</summary>
/// <param name="PressedAt">ボタンを押し下げた時刻（<see cref="Environment.TickCount64"/>。プロセスをまたいで同じ時計）。
/// 押し下げで閉じたばかりのメニューを、同じ押しで開き直さないために使う。</param>
internal sealed record RoomMenu(int X, int Y, long PressedAt);

/// <summary>箱の帯に出す、部屋のいまの様子。変わるたびに部屋が送る。</summary>
internal sealed record RoomReport
{
    public int ProcessId { get; init; }
    public long Window { get; init; }
    public Guid? WorkspaceId { get; init; }
    /// <summary>ワークスペースのプライマリ。まだ何も開いていなければ null。</summary>
    public string? Folder { get; init; }
    public string? Label { get; init; }
    public string[] Folders { get; init; } = [];

    /// <summary>並べ方の名前（分割／ドック）と、いま中心にある面。</summary>
    public string Mode { get; init; } = "";
    public string ModeDetail { get; init; } = "";
    public string ModeToolTip { get; init; } = "";
    /// <summary>中心の面のアイコンの線（パスの文字列）。</summary>
    public string? ModeIcon { get; init; }

    /// <summary>ターミナルの進捗（<c>TaskbarItemProgressState</c> の名前と 0〜1）。</summary>
    public string Progress { get; init; } = "None";
    public double ProgressValue { get; init; }

    /// <summary>配列は中身で比べる（同じ様子を送り直さない）。</summary>
    public bool Equals(RoomReport? other)
        => other is not null && BoxOps.Write(this) == BoxOps.Write(other);

    public override int GetHashCode() => HashCode.Combine(ProcessId, Label, Mode);
}
