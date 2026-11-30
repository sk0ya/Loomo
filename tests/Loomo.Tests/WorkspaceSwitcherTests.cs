using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>ワークスペース切替の段の順番（<see cref="WorkspaceSwitcher"/>）。入れ替えると前の部屋のタブが化ける・Git の枝がすり替わる・棚が空になる。</summary>
public class WorkspaceSwitcherTests
{
    private sealed class FakeView(WorkspaceTransitionGate gate) : IWorkspaceRoomView
    {
        public List<string> Steps { get; } = [];
        public List<bool> SwitchingDuring { get; } = [];
        public bool TrailSuppressed { get; set; }
        private void Add(string step) { Steps.Add(step); SwitchingDuring.Add(gate.IsSwitching); }
        public void SaveNow() => Add("saveNow");
        public Task SwitchTrailAsync(WorkspaceSnapshot workspace) { Add($"trail(suppressed={TrailSuppressed})"); return Task.CompletedTask; }
        public void LeaveCurrent(WorkspaceSnapshot next) => Add("leave");
        public void RestoreFolders(WorkspaceSnapshot workspace) => Add("folders");
        public void RestorePanels(WorkspaceSnapshot workspace) => Add("panels");
        public void RestorePaneLayout(WorkspaceSnapshot workspace) => Add("layout");
        public Task YieldAsync() { Add("yield"); return Task.CompletedTask; }
        public Task RestoreTerminalsAsync(WorkspaceSnapshot workspace) { Add("terminals"); return Task.CompletedTask; }
        public void RestoreEditors(WorkspaceSnapshot workspace) => Add("editors");
        public Task RestoreBrowsersAsync(WorkspaceSnapshot workspace) { Add("browsers"); return Task.CompletedTask; }
        public void FinishRestore(WorkspaceSnapshot workspace) => Add("finish");
        public void ScheduleSave() => Add("scheduleSave");
    }

    private static (WorkspaceTransitionGate Gate, FakeView View, WorkspaceSwitcher Sut) Create()
    {
        var gate = new WorkspaceTransitionGate();
        var view = new FakeView(gate);
        return (gate, view, new WorkspaceSwitcher(gate, view));
    }

    [Fact]
    public void 出ていく部屋を先に書き切り_フォルダー_ペイン_配置_タブの順に戻し_最後に保存を予約する()
    {
        var (_, view, sut) = Create();
        sut.SwitchAsync(new WorkspaceSnapshot { Name = "B" }, captureCurrent: true).GetAwaiter().GetResult();
        Assert.Equal(
            ["saveNow", "trail(suppressed=True)", "leave", "folders", "panels", "layout", "yield",
             "terminals", "yield", "editors", "yield", "browsers", "finish", "scheduleSave"],
            view.Steps);
    }

    [Fact]
    public void 起動の最初の部屋はフォルダーの読み込みを最初の描画の後へ回し_出ていく部屋は書かない()
    {
        var (_, view, sut) = Create();
        sut.SwitchAsync(new WorkspaceSnapshot { Name = "A" }, captureCurrent: false, deferHydration: true).GetAwaiter().GetResult();
        Assert.DoesNotContain("saveNow", view.Steps);
        Assert.True(view.Steps.IndexOf("folders") > view.Steps.IndexOf("yield"));
        Assert.True(view.Steps.IndexOf("folders") < view.Steps.IndexOf("terminals"));
    }

    [Fact]
    public void 切替の間は関所を閉じ_終われば開けて軌跡の記録を元に戻す()
    {
        var (gate, view, sut) = Create();
        view.TrailSuppressed = false;
        sut.SwitchAsync(new WorkspaceSnapshot { Name = "B" }, captureCurrent: true).GetAwaiter().GetResult();
        Assert.False(view.SwitchingDuring[0]);                   // 出ていく部屋の保存は関所の前
        Assert.All(view.SwitchingDuring.Skip(1), Assert.True);   // それ以降の段はすべて切替の最中
        Assert.False(gate.IsSwitching);
        Assert.False(view.TrailSuppressed);
    }
}
