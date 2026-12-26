using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
namespace sk0ya.Loomo.App.Input;

/// <summary>1 コマンドの現在状態（設定画面・パレット表示用）。</summary>
/// <param name="Descriptor">コマンドのメタデータ。</param>
/// <param name="Effective">実効ジェスチャ（未割当なら null）。</param>
/// <param name="IsCustom">ユーザーが既定から変更しているか。</param>
/// <param name="ConflictId">同じジェスチャを持つ別コマンドの Id（競合）。無ければ null。</param>
public sealed record KeybindingRow(
    CommandDescriptor Descriptor,
    KeySequence? Effective,
    bool IsCustom,
    string? ConflictId);

/// <summary>
/// コマンド既定（<see cref="CommandCatalog"/>）にユーザー上書き（<see cref="LoomoSettings.Keybindings"/>）を
/// 重ねて「実効バインド」を解決する中央サービス。キーディスパッチ・コマンドパレット・設定画面が共有する。
/// 変更は共有 <see cref="LoomoSettings"/> へ書き戻して即永続化し、<see cref="Changed"/> で購読側へ通知する。
/// </summary>
public sealed class KeybindingService
{
    private readonly LoomoSettings _settings;
    private readonly SettingsStore _store;

    /// <summary>実効バインドが変わったとき（再割り当て・リセット）に発火する。</summary>
    public event Action? Changed;

    private Dictionary<string, KeySequence> _effective = new();

    public KeybindingService(LoomoSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        Rebuild();
    }

    /// <summary>実効バインド表（未割当コマンドは含めない）。Id → ジェスチャ。</summary>
    public IReadOnlyDictionary<string, KeySequence> Effective => _effective;

    /// <summary>コマンドの実効ジェスチャ（未割当なら null）。</summary>
    public KeySequence? For(string id) => _effective.TryGetValue(id, out var seq) ? seq : null;

    /// <summary>そのジェスチャに割り当たっているコマンド Id（無ければ null）。<paramref name="exceptId"/> は除外。</summary>
    public string? CommandAt(KeySequence sequence, string? exceptId = null)
    {
        foreach (var (id, seq) in _effective)
            if (!string.Equals(id, exceptId, StringComparison.Ordinal) && seq.Equals(sequence))
                return id;
        return null;
    }

    public bool IsCustom(string id) => _settings.Keybindings.Overrides.ContainsKey(id);

    /// <summary>キーを割り当てられる操作か（キーボード設定に載る操作。パレットにだけある行は載らない）。</summary>
    public bool CanBind(string? id) => id is { Length: > 0 } && CommandCatalog.Find(id, _settings) is not null;

    /// <summary>勧めるキーの候補（この順に空いているものから）。Ctrl+Alt と数字は既定でほとんど使っておらず、押し間違えても害の少ない組み。</summary>
    public static readonly IReadOnlyList<KeyChord> SuggestionPool =
        Enumerable.Range(1, 9).Append(0).Select(n => new KeyChord(ModifierKeys.Control | ModifierKeys.Alt, Key.D0 + n))
            .Concat(Enumerable.Range(1, 9).Append(0).Select(n => new KeyChord(
                ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, Key.D0 + n)))
            .ToList();

    /// <summary>
    /// いまどの操作にも割り当たっていないキーを <paramref name="count"/> 個まで（Wox v2.5.4 の「空いているキーを 3 つまで勧める」・§24.126）。
    /// 2 打鍵のキーの 1 打目になっているもの（Ctrl+K など）も外す——割り当てると 2 打目を待つようになって、どちらも押せなくなる。
    /// </summary>
    public IReadOnlyList<KeySequence> FreeKeys(int count = 3)
    {
        var used = _effective.Values.Select(seq => seq.First).ToHashSet();
        return SuggestionPool.Where(chord => !used.Contains(chord)).Take(count).Select(chord => new KeySequence(chord)).ToList();
    }

    /// <summary>設定画面用に全コマンドの現在状態を列挙する（カタログ順）。</summary>
    public IEnumerable<KeybindingRow> Rows()
    {
        foreach (var descriptor in CommandCatalog.WithUserCommands(_settings))
        {
            var effective = For(descriptor.Id);
            var conflict = effective is null ? null : CommandAt(effective, descriptor.Id);
            yield return new KeybindingRow(descriptor, effective, IsCustom(descriptor.Id), conflict);
        }
    }

    /// <summary>コマンドに新しいジェスチャを割り当てる。null は「未割当にする」。
    /// 既定と一致するなら上書きを消して既定へ戻す。永続化して <see cref="Changed"/> を発火する。</summary>
    public void Rebind(string id, KeySequence? sequence)
    {
        if (CommandCatalog.Find(id, _settings) is not { } descriptor) return;
        var defaultSeq = KeySequence.TryParse(descriptor.DefaultBinding);
        var overrides = _settings.Keybindings.Overrides;

        if (SequenceEquals(sequence, defaultSeq))
            overrides.Remove(id);                       // 既定と同じ → 上書き不要
        else if (sequence is null)
            overrides[id] = "";                         // 既定を明示的に外す（未割当）
        else
            overrides[id] = sequence.Format();

        Persist();
    }

    /// <summary>コマンドの顔ぶれが変わった（設定からスクリプトのコマンドを足した・外した・題を変えた、§24.106）。
    /// 実効バインドを組み直して知らせる——キーの実行・設定画面の一覧がそれを追う。</summary>
    public void Refresh()
    {
        Rebuild();
        Changed?.Invoke();
    }

    /// <summary>1 コマンドを既定へ戻す。</summary>
    public void Reset(string id)
    {
        if (_settings.Keybindings.Overrides.Remove(id))
            Persist();
    }

    /// <summary>すべてのコマンドを既定へ戻す。</summary>
    public void ResetAll()
    {
        if (_settings.Keybindings.Overrides.Count == 0) return;
        _settings.Keybindings.Overrides.Clear();
        Persist();
    }

    private void Persist()
    {
        Rebuild();
        try { _store.Save(_settings); } catch { /* 保存失敗でも in-memory は反映済み */ }
        Changed?.Invoke();
    }

    private void Rebuild()
    {
        var map = new Dictionary<string, KeySequence>(StringComparer.Ordinal);
        var overrides = _settings.Keybindings.Overrides;
        foreach (var descriptor in CommandCatalog.WithUserCommands(_settings))
        {
            KeySequence? seq;
            if (overrides.TryGetValue(descriptor.Id, out var custom))
                seq = KeySequence.TryParse(custom);     // 空・不正 → 未割当
            else
                seq = KeySequence.TryParse(descriptor.DefaultBinding);

            if (seq is not null)
                map[descriptor.Id] = seq;
        }
        _effective = map;
    }

    private static bool SequenceEquals(KeySequence? a, KeySequence? b)
        => a is null ? b is null : a.Equals(b);
}
