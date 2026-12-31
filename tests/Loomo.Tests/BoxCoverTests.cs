using System.IO;
using System.Windows;
using System.Windows.Interop;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.Tests;

/// <summary>箱が部屋を覆ったことの見つけ方と、その記録（§21.6.1）。</summary>
[Collection(WpfWindowCollection.Name)]
public sealed class BoxCoverTests
{
    [Fact]
    public void 手前にある窓だけを手前と答え_隠れた窓は数えない() => RunSta(() =>
    {
        var (a, b) = (new Window { Width = 100, Height = 100 }.ShowOffscreen(), new Window { Width = 100, Height = 100 }.ShowOffscreen());
        try
        {
            IntPtr first = new WindowInteropHelper(a).Handle, second = new WindowInteropHelper(b).Handle;
            BoxNative.PutBelow(second, first);
            Assert.True(BoxNative.IsAbove(first, second));
            Assert.False(BoxNative.IsAbove(second, first));

            BoxNative.PutBelow(first, second);
            Assert.True(BoxNative.IsAbove(second, first));

            a.Hide();
            Assert.False(BoxNative.IsAbove(second, first));
        }
        finally
        {
            a.Close();
            b.Close();
        }
    });

    [Fact]
    public void 重なりの記録には窓の状態と時間だけが残る()
    {
        var root = Directory.CreateTempSubdirectory("loomo-box-trace-").FullName;
        try
        {
            var path = Path.Combine(root, "box-trace.jsonl");
            var log = new TerminalTraceLog(path);
            log.Box("box-uncovered", "box", raised: true, giving: false, holds: false, boxTop: true, roomTop: false, ms: 130, tries: 1);
            log.Flush();

            using var line = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(["t", "kind", "front", "raised", "giving", "holds", "boxTop", "roomTop", "ms", "tries"],
                line.RootElement.EnumerateObject().Select(p => p.Name));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void RunSta(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { exception = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (exception is not null) throw exception;
    }
}
