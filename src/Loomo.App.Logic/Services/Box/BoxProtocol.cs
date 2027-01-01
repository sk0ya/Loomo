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
    /// <summary>この部屋で動いているもの（<see cref="RoomRunning"/>）が変わった。</summary>
    public const string Running = "box.running";
    /// <summary>箱の窓と部屋の並びへの操作（<see cref="BoxCommand"/>）。</summary>
    public const string Command = "box.command";
    /// <summary>ペインの全画面（F11）を始めた・終えた（部屋の PID:on / PID:off）。そのあいだ箱はその部屋を動かさない。</summary>
    public const string Fullscreen = "box.fullscreen";
    /// <summary>タスクバーを点滅させる。</summary>
    public const string Flash = "box.flash";
    /// <summary>新しい版へ入れ替えてよいか、開いている部屋ぜんぶに聞く。答えの <c>Payload</c> が止める理由（無ければ null）。</summary>
    public const string Blocker = "box.blocker";

    /// <summary>ほかのワークスペースのファイルを、そのワークスペースのタブへ移って開く（<see cref="ExternalOpenRequest"/>）。</summary>
    public const string Open = "box.open";

    /// <summary>箱のファイル一覧で、その場所を出す（<see cref="FilesPlaceOrder"/>）。</summary>
    public const string Files = "box.files";

    // ── 箱 → 箱
    /// <summary>部屋を全部渡して閉じるので、次に開くときの部屋と並びを覚える役も引き継いでほしい。</summary>
    public const string Inherit = "box.inherit";

    // ── 箱 → 部屋
    /// <summary>ほかの部屋が開いているワークスペース（ID の並び）。部屋はそれを 2 つ目として開かない。</summary>
    public const string Others = "room.others";
    /// <summary>この部屋のまま別のワークスペースへ切り替える（フォルダーのパス）。</summary>
    public const string Workspace = "room.workspace";
    /// <summary>部屋の窓を覆う・戻す（on／off）。隠すのと違い、箱に敷いた写しには映り続ける。覆えるのは自分の窓だけなので部屋へ頼む。</summary>
    public const string Veil = "room.veil";
    /// <summary>出した窓が描き終えたら返事をしてほしい（<see cref="RoomDrawn"/>）。</summary>
    public const string Drawn = "room.drawn";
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
    /// <summary>帯の検索欄に打たれた語で、ファイルの中身を探す（検索の画面を開く）。中身は <see cref="RoomSearch"/>。</summary>
    public const string Search = "room.search";
    /// <summary>箱の Work Items の行を、この部屋で開く・始める（<see cref="WorkItemOrder"/>）。</summary>
    public const string WorkItem = "room.workItem";
    /// <summary>箱のファイル一覧からの頼み（<see cref="FilesOrder"/>）。</summary>
    public const string FilesDo = "room.filesDo";
    /// <summary>箱のファイル一覧の「場所」に出すもの（<see cref="FilesFacts"/>）を聞く。</summary>
    public const string FilesFacts = "room.filesFacts";
    /// <summary>ピン留めを付け外しする（<see cref="FilesPin"/> → 付け外しした後の <see cref="FilesFacts"/>）。</summary>
    public const string FilesPin = "room.filesPin";
    /// <summary>箱のファイル一覧で動かすファイルの、参照の更新（<see cref="FileMoveOrder"/> → 直すファイルの数）。</summary>
    public const string FileMove = "room.fileMove";
    /// <summary>検索欄に打っている途中の語の候補（<see cref="RoomSearch"/> → <see cref="SearchSuggestion"/> の並び）。空の語ならやめる。</summary>
    public const string Suggest = "room.suggest";
    /// <summary>箱の「動いているもの」の行への操作（<see cref="RunningOrder"/>）。</summary>
    public const string RunningDo = "room.runningDo";
    /// <summary>ターミナルのタブ（ID）の画面の末尾を見せる。取れなければ <c>Payload</c> は null。</summary>
    public const string Peek = "room.peek";
    /// <summary>そのタブへ 1 行送る（<see cref="PeekInput"/>）。自分の箱からの頼みだけを受ける。</summary>
    public const string PeekSend = "room.peekSend";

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
    public const string MoveRoomLeft = "moveLeft", MoveRoomRight = "moveRight", RoomToNewWindow = "newWindow";
    public const string ShowRunning = "running", ShowWorkItems = "workItems", ShowFiles = "files";
    /// <summary>部屋で検索の画面を開いた。探す場所を検索欄のものに合わせてほしい。</summary>
    public const string SearchPlace = "searchPlace";
    /// <summary>部屋の検索の画面で、このワークスペースだけに戻した。検索欄も合わせてほしい。</summary>
    public const string SearchHere = "searchHere";
}

/// <summary>部屋の窓が出て、描き終えるまで（頼みを受けてからの ms）。</summary>
internal sealed record RoomDrawn(long Shown, long Painted);

/// <summary>帯の検索欄からの頼み。</summary>
/// <param name="Place">ほかのワークスペースも探すときの場所。null なら受け取った部屋のワークスペース。</param>
/// <param name="Text">空でなければ、その語で探した結果を出す。空なら <paramref name="Ask"/> に従う。</param>
internal sealed record RoomSearch(string Text, ViewModels.SearchPlace? Place, RoomSearchAsk Ask = RoomSearchAsk.Toggle);

/// <summary>語の無い頼み。</summary>
internal enum RoomSearchAsk
{
    /// <summary>検索の画面を開く。開いていれば閉じる。</summary>
    Toggle,
    /// <summary>開いているときだけ、探す場所を合わせる。</summary>
    Place,
}

/// <summary>部屋の窓を置く場所（物理ピクセル）。</summary>
/// <param name="Shown">いま前に出す部屋か。false なら、焦点を奪わずに画面の外で支度だけする。</param>
internal sealed record RoomPlace(int Left, int Top, int Width, int Height, bool Shown);

/// <summary>部屋で動いているものの一覧（並べ終えたもの）。</summary>
internal sealed record RoomRunning(int ProcessId, RunningEntry[] Entries);

/// <summary>箱の一覧の行（<see cref="RunningEntry.Key"/>）への操作。</summary>
internal sealed record RunningOrder(string Action, string Key)
{
    public const string Go = "go", Stop = "stop", Snooze = "snooze", Unsnooze = "unsnooze";
}

/// <summary>箱の Work Items からの頼み。どれか 1 つだけが入る。</summary>
/// <param name="Url">ブラウザペインで開くページ（<paramref name="Title"/> はタブの名前）。</param>
/// <param name="Start">この課題で作業を始める（ブランチとワークツリーを作るダイアログを出す）。</param>
/// <param name="Pull">この PR でできること（読む・差分・ワークツリー）を並べる。</param>
internal sealed record WorkItemOrder(string? Url = null, string? Title = null, WorkTicket? Start = null, AzureDevOpsPullRequest? Pull = null);

/// <summary>箱のファイル一覧で出す場所。</summary>
/// <param name="Folder">どのワークスペースのカラムで出すか（プライマリフォルダー）。</param>
internal sealed record FilesPlaceOrder(string Folder, string Path);

internal sealed record PeekInput(Guid Tab, string Text);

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

    /// <summary>人の番の数（もう見た「返事待ちかも」は除く）。</summary>
    public int Attention { get; init; }
    /// <summary>作業中の Claude Code が居る。</summary>
    public bool IsWorking { get; init; }

    /// <summary>ターミナルの進捗（<c>TaskbarItemProgressState</c> の名前と 0〜1）。</summary>
    public string Progress { get; init; } = "None";
    public double ProgressValue { get; init; }

    /// <summary>配列は中身で比べる（同じ様子を送り直さない）。</summary>
    public bool Equals(RoomReport? other)
        => other is not null && BoxOps.Write(this) == BoxOps.Write(other);

    public override int GetHashCode() => HashCode.Combine(ProcessId, Label);
}
