using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>Diff で選んだ行について Claude Code に頼む（§24.114）：渡す場所・抜き出し・入力欄へ打つ文字列。</summary>
public class ClaudeInstructionTests
{
    private const string Cwd = @"C:\w\app";
    private const string File = @"C:\w\app\src\Main.cs";

    [Fact]
    public void 右がいまのファイルなら行の場所に頼みごとを続ける()
    {
        var selection = DiffClaudeSelection.ForCurrentFile(File, 17, 11);

        Assert.Equal("Main.cs 12–18 行", selection.Place);
        Assert.Null(selection.Excerpt);
        var input = ClaudeHandoffInput.ComposeInstruction(
            new ClaudeHandoffRequest(selection.Locations, "  ここを短くして  "), null, Cwd);
        Assert.Equal("@src/Main.cs#L12-18 ここを短くして", input);
    }

    [Fact]
    public void 複数行の頼みごとは括弧付き貼り付けで包み参照は包まない()
    {
        var request = new ClaudeHandoffRequest([new ClaudeHandoffLocation(File, 4, 4)], "一行目\r\n二行目");

        var input = ClaudeHandoffInput.ComposeInstruction(request, null, Cwd);

        Assert.Equal("@src/Main.cs#L5 \u001b[200~一行目\n二行目\u001b[201~", input);
        Assert.DoesNotContain('\r', input);   // Enter は少し置いてから別に押す
    }

    [Fact]
    public void 抜き出しは一時ファイルの参照で渡す()
    {
        var request = new ClaudeHandoffRequest([], "なぜ消した？");

        Assert.Equal(@"@C:\Temp\Loomo\handoff\diff-selection-1.md なぜ消した？",
            ClaudeHandoffInput.ComposeInstruction(request, @"C:\Temp\Loomo\handoff\diff-selection-1.md", Cwd));
    }

    [Fact]
    public void 左右並びの抜き出しは前と後を記号で分け見出しは飛ばす()
    {
        DiffSideRowVm[] rows =
        [
            new("Header", "@@ -1 +1 @@", "Header", "@@ -1 +1 @@", "", ""),
            new("Context", "a", "Context", "a", "1", "1"),
            new("Removed", "old", "Added", "new", "2", "2"),
            new("Removed", "gone", "Empty", "", "3", ""),
        ];

        var selection = DiffClaudeSelection.FromSideRows(File, "Main.cs ⇄ Claude の変更", rows, 3, 0, left: true);

        Assert.NotNull(selection);
        Assert.Empty(selection!.Locations);
        Assert.Equal("Main.cs の前の版 1–3 行（選んだ行を抜き出して渡す）", selection.Place);
        Assert.Contains("- ファイル: " + File, selection.Excerpt);
        Assert.Contains("- 差分: Main.cs ⇄ Claude の変更", selection.Excerpt);
        Assert.Contains("```diff\n a\n-old\n+new\n-gone\n```", selection.Excerpt!.Replace("\r\n", "\n"));
        Assert.DoesNotContain("@@", selection.Excerpt);
    }

    [Fact]
    public void 行の無い選択は渡さない()
    {
        DiffSideRowVm[] rows = [new("Header", "@@", "Header", "@@", "", "")];

        Assert.Null(DiffClaudeSelection.FromSideRows(File, "", rows, 0, 0, left: false));
        Assert.Null(DiffClaudeSelection.FromSideRows(File, "", rows, -1, -1, left: false));
    }

    [Fact]
    public void 統合表示の抜き出しはパッチの記号をそのまま使う()
    {
        DiffRowVm[] rows =
        [
            new("Header", "@@ -1,2 +1,2 @@") { Prefixed = true },
            new("Removed", "-old") { Prefixed = true },
            new("Added", "+new") { Prefixed = true },
            new("Added", "plain"),   // アドホック比較の行は記号を持たない
        ];

        var selection = DiffClaudeSelection.FromUnifiedRows(File, "", rows, [3, 1, 2, 0, 9]);

        Assert.NotNull(selection);
        Assert.Equal("Main.cs の選んだ 3 行（抜き出して渡す）", selection!.Place);
        Assert.Contains("```diff\n-old\n+new\n+plain\n```", selection.Excerpt!.Replace("\r\n", "\n"));
        Assert.DoesNotContain("- 差分:", selection.Excerpt);
    }

    [Fact]
    public void 頼みごとが空なら送らない()
    {
        var handoff = new ClaudeHandoff();
        var received = 0;
        handoff.Instructed += _ => received++;
        var target = new ClaudeHandoffTarget(System.Guid.NewGuid(), "x");

        handoff.Instruct(new ClaudeInstruction(target, new ClaudeHandoffRequest([], "  ")));
        handoff.Instruct(new ClaudeInstruction(target, new ClaudeHandoffRequest([], "直して")));

        Assert.Equal(1, received);
    }

    [Fact]
    public void 決まった頼みごとは名前が重ならず聞くだけのものは変えないよう添える()
    {
        var presets = DiffClaudeRequest.Presets;

        Assert.Equal(presets.Count, presets.Select(p => p.Label).Distinct().Count());
        Assert.All(presets, p => Assert.False(string.IsNullOrWhiteSpace(p.Note)));
        Assert.Contains("変えないで", presets.Single(p => p.Label == "理由を聞く").Note);
        Assert.Contains("先に教えて", presets.Single(p => p.Label == "見落としを探す").Note);
    }

    private static readonly string Rule = new('─', 84);

    /// <summary>Claude Code の画面の末尾（実物の形：上に会話・横線 2 本に挟まれた入力欄・下に状態の行）。</summary>
    private static string Screen(params string[] box) =>
        string.Join("\n", ["● 直しました。", "", "✻ Worked for 35s", "", Rule, .. box, Rule,
            "  ⏵⏵ auto mode on (shift+tab to cycle) · esc to interrupt"]);

    [Fact]
    public void 入力欄が空なら書きかけは無い()
    {
        var draft = ClaudePromptDraft.Parse(Screen(">"));

        Assert.NotNull(draft);
        Assert.Equal("", draft!.Text);
        Assert.False(draft.CanTake);
    }

    [Fact]
    public void 書きかけを読み改行して書いた行は改行のまま()
    {
        var draft = ClaudePromptDraft.Parse(Screen("> 一行目を直して", "  二行目も"));

        Assert.Equal("一行目を直して\n二行目も", draft!.Text);
        Assert.True(draft.CanTake);
    }

    [Fact]
    public void 右端まで埋まった行は折り返しとしてつなぐ()
    {
        var full = new string('a', 82);   // 「> 」の 2 桁＋82 桁＝横線と同じ 84 桁
        var wide = new string('あ', 41);   // 全角は 2 桁

        Assert.Equal(full + "bbb", ClaudePromptDraft.Parse(Screen("> " + full, "  bbb"))!.Text);
        Assert.Equal(wide + "い", ClaudePromptDraft.Parse(Screen("> " + wide, "  い"))!.Text);
    }

    [Fact]
    public void 貼り付けや画像を含む書きかけは持ってこない()
    {
        Assert.False(ClaudePromptDraft.Parse(Screen("> [Pasted text #1 +20 lines] これを見て"))!.CanTake);
        Assert.True(ClaudePromptDraft.Parse(Screen("> [Image #2] この画面"))!.HasAttachments);
    }

    [Fact]
    public void 空の入力欄に薄く出る例は書きかけにしない()
    {
        Assert.Equal("", ClaudePromptDraft.Parse(Screen("> Try \"fix lint errors\""))!.Text);
    }

    [Fact]
    public void 入力欄が見えないときは読まない()
    {
        Assert.Null(ClaudePromptDraft.Parse(null));
        Assert.Null(ClaudePromptDraft.Parse("Do you want to proceed?\n❯ 1. Yes\n  2. No"));
        Assert.Null(ClaudePromptDraft.Parse(Screen("! git status")));   // Bash モード
    }
}
