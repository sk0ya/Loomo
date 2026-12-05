using System.Collections.Generic;
using System.ComponentModel;

namespace sk0ya.Loomo.App.Services;

/// <summary>渡す場所 1 つ（行は 0 始まり。無ければファイルごと）。</summary>
public sealed record ClaudeHandoffLocation(string FilePath, int? StartLine0 = null, int? EndLine0 = null);

/// <summary>
/// Claude Code へ渡してほしい、という頼み。場所（<c>@参照</c>）を並べ、<see cref="Note"/> があれば後ろに続ける。
/// <see cref="DocumentText"/> があれば、それを一時ファイルに書いてその <c>@参照</c> を渡す（長いものが頼みごとを埋めないように）。
/// どちらも入力するだけで、送信はしない（§24.3.1）。
/// </summary>
/// <param name="TargetTabId">渡し先にしたい Claude Code のタブ（その差分を見せた会話など）。そこに Claude が居なければ、いつもの宛先。</param>
public sealed record ClaudeHandoffRequest(
    IReadOnlyList<ClaudeHandoffLocation> Locations,
    string? Note = null,
    string? DocumentName = null,
    string? DocumentText = null,
    System.Guid? TargetTabId = null);

/// <summary>渡し先の Claude Code（ターミナルのタブと、人に見せる名前）。</summary>
public sealed record ClaudeHandoffTarget(System.Guid TabId, string Name);

/// <summary>
/// 人が Loomo で書いた頼みごとを、決まったタブの Claude Code へ<b>送る</b>（§24.114）。場所（<see cref="ClaudeHandoffRequest.Locations"/>・
/// 抜き出し）と頼みごと（<see cref="ClaudeHandoffRequest.Note"/>）を入力欄へ入れて Enter まで押す。Claude が作業中・承認待ちなら、
/// 入力を待つ状態になってから送る。
/// </summary>
public sealed record ClaudeInstruction(ClaudeHandoffTarget Target, ClaudeHandoffRequest Request);

/// <summary>
/// 問題・失敗したテスト・Git の変更・Diff の一覧から Claude Code へ渡す口（§24.112）。右クリックの項目は XAML にあり、
/// ターミナルのタブを知らないので、ここを 1 つの窓口にする：「Claude が居るか」は <see cref="IsAvailable"/>
/// （ShellWindow が Claude の印の動きに合わせて書く・項目の出し入れに使う）、頼みは <see cref="Requested"/>（ShellWindow が受けて
/// エディタの場所を渡すのと同じ道へ流す）。テスト一覧の <c>CompareRequested</c> と同じく、部屋に 1 つ。UI スレッド専用。
/// </summary>
public sealed class ClaudeHandoff : INotifyPropertyChanged
{
    public static ClaudeHandoff Instance { get; } = new();

    private bool _isAvailable;

    /// <summary>ターミナルで Claude Code が動いているか。偽の間は渡す項目を出さない。</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        set
        {
            if (_isAvailable == value) return;
            _isAvailable = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAvailable)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>渡してほしい（ShellWindow が受ける）。</summary>
    public event System.Action<ClaudeHandoffRequest>? Requested;

    public void Request(ClaudeHandoffRequest request)
    {
        if (request.Locations.Count == 0 && request.DocumentText is null)
            return;
        Requested?.Invoke(request);
    }

    private System.Func<System.Guid?, ClaudeHandoffTarget?>? _resolveTarget;

    /// <summary>宛先の決め方を渡す（部屋が起動時に 1 回）。</summary>
    public void UseTargetResolver(System.Func<System.Guid?, ClaudeHandoffTarget?> resolve) => _resolveTarget = resolve;

    /// <summary>渡し先の Claude Code。<paramref name="preferredTab"/> を渡したら、そのタブに Claude が居るときだけそれ（居なければ null）。
    /// 渡さなければ、前に出ているタブ（Claude なら）か最後に動いた Claude。</summary>
    public ClaudeHandoffTarget? TargetFor(System.Guid? preferredTab) => _resolveTarget?.Invoke(preferredTab);

    /// <summary>頼みごとを送ってほしい（部屋が受ける）。</summary>
    public event System.Action<ClaudeInstruction>? Instructed;

    public void Instruct(ClaudeInstruction instruction)
    {
        if (string.IsNullOrWhiteSpace(instruction.Request.Note))
            return;
        Instructed?.Invoke(instruction);
    }
}
