using System.Text.Json.Nodes;

namespace sk0ya.Loomo.App.Services;

/// <summary>部屋に出ている Viewer（ペインと切り離した窓の両方）への知らせ（窓口）。実体は ShellWindow。</summary>
internal interface IRoomViewers
{
    /// <summary><paramref name="requiredApi"/> を宣言している Viewer にだけ、イベント <paramref name="name"/> を届ける。</summary>
    void Emit(string name, JsonNode? data, string requiredApi);

    /// <summary>Viewer のペインにその Viewer を出す（ペインを作っていなければ作る）。読めなければ null。</summary>
    Task<ViewerTabHost?> ShowAsync(string id);

    /// <summary>人がその Viewer を開く（パレット・キー）。ペインを出して前へ。</summary>
    void Open(string id);

    /// <summary>「パスを指定して開く」のカードを出す（ペインを出して前へ）。</summary>
    void ShowOpenCard();
}
