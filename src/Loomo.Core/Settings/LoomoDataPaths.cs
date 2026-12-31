namespace sk0ya.Loomo.Core.Settings;

/// <summary>
/// Loomo が自分のデータ（設定・ワークスペース・軌跡・履歴…）を置くフォルダー。既定は <c>%APPDATA%\Loomo</c>。
/// <para>環境変数 <c>LOOMO_DATA_DIR</c> があればそこを使う（開発中のビルドを、普段使いの Loomo と別のデータで動かすため・
/// <c>tools/dev/Start-LoomoDev.ps1</c>）。そのときマシンごとの置き場（<see cref="Local"/>）も <c>&lt;データ&gt;\local</c> へ移す。</para>
/// <para>ここに無いもの——MCP の窓口（<c>mcp-endpoint.json</c>）・橋の exe・端末の常駐ホスト・フックのスクリプト——は、
/// 同時に動く Loomo すべてで共有する前提なので、いつも <c>%LOCALAPPDATA%\Loomo</c> のまま。</para>
/// </summary>
public static class LoomoDataPaths
{
    public const string DataDirectoryVariable = "LOOMO_DATA_DIR";

    private static readonly Lazy<string?> Override = new(() =>
        Environment.GetEnvironmentVariable(DataDirectoryVariable) is { Length: > 0 } dir ? Path.GetFullPath(dir) : null);

    /// <summary>データのフォルダー（既定 <c>%APPDATA%\Loomo</c>）。</summary>
    public static string Roaming => Override.Value
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Loomo");

    /// <summary>このデータに結び付くマシンごとの置き場（既定 <c>%LOCALAPPDATA%\Loomo</c>）。MCP の橋・常駐の端末など。</summary>
    public static string Local => Override.Value is { } dir
        ? Path.Combine(dir, "local")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Loomo");

    /// <summary>既定と違うフォルダーで動いているか（開発用のデータなど）。</summary>
    public static bool IsOverridden => Override.Value is not null;

    /// <summary>起動の最初に呼ぶ：指定を読んで覚え、この process の環境変数からは消す。消さないと子（端末の常駐ホスト→
    /// そこから起こすすべてのシェル）に受け継がれ、そのシェルから起こした別の Loomo まで開発用のデータを使ってしまう
    /// （常駐ホストは最初に起こした Loomo の環境のまま、ほかの Loomo のタブのシェルも起こす）。</summary>
    public static void Capture()
    {
        _ = Override.Value;
        Environment.SetEnvironmentVariable(DataDirectoryVariable, null);
    }

    /// <summary>別の Loomo（部屋・新しい版）を起こすとき、同じデータを使わせる。<see cref="Capture"/> で環境から消してあるので、
    /// 渡さないと開発版から起こしたものが普段使いのデータで立ち上がる。</summary>
    public static void PassTo(System.Diagnostics.ProcessStartInfo start)
    {
        if (IsOverridden)
            start.Environment[DataDirectoryVariable] = Roaming;
    }
}
