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
public sealed record ClaudeHandoffRequest(
    IReadOnlyList<ClaudeHandoffLocation> Locations,
    string? Note = null,
    string? DocumentName = null,
    string? DocumentText = null);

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
}
