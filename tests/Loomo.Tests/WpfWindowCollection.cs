namespace sk0ya.Loomo.Tests;

/// <summary>自前の STA スレッドで本物のウィンドウを Show するテストを、ほかのコレクションと同時に走らせない。
///
/// <para>WPF のレンダースレッドはプロセスに1本で、ディスパッチャ（STA スレッド）ごとのウィンドウがそれを共有する。
/// 並列実行で複数のスレッドがウィンドウを出し入れすると、まれに <c>UCEERR_RENDERTHREADFAILURE</c> で
/// テストホストごと落ちる（2026-11-29、全体8回の実行で1回）。共有ディスパッチャに相乗りするテストは
/// <see cref="WpfViewTests"/> に入れる。</para></summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WpfWindowCollection
{
    public const string Name = "WPF windows on own STA threads";
}
