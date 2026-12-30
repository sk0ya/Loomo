using System.Security.Cryptography;
using System.Text;

namespace sk0ya.Loomo.Core.Files;

/// <summary>
/// 全体の情報（設定・ワークスペース一覧・ブックマークなど、<b>同時に動くすべての Loomo が同じファイルを使うもの</b>）の読み書き。
/// 手元の内容で丸ごと書くと、別の Loomo がその間に足したものを消してしまうので、書くときは必ず
/// 「1 人ずつ入る → いまの中身を読む → 自分の変更だけを当てる → 差し替える」を <see cref="Update"/> で行う。
/// <para>入れるのは同じログオンセッションで 1 人だけ（ファイルのパスごとの名前付きミューテックス。プロセスもスレッドもまたぐ。
/// 同じスレッドは重ねて入れる）。持ち主が固まっているときは <see cref="Patience"/> で諦めて進む——設定を 1 つ変えるだけで
/// 画面が永久に止まるより、まれに後勝ちになるほうがよい。</para>
/// </summary>
public static class ExclusiveFile
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>入る。返り値を捨てると出る。読み直しと書き込みを自分で行うところ用（ふつうは <see cref="Update"/>）。</summary>
    public static IDisposable Enter(string path) => new Turn(path);

    /// <summary>いまの中身。無ければ null。</summary>
    public static string? Read(string path)
    {
        using var turn = Enter(path);
        return ReadCurrent(path);
    }

    /// <summary>
    /// 1 人ずつ入って書き換える。<paramref name="change"/> にはいまの中身（無ければ null）が渡り、返したものに差し替える。
    /// null か同じ文字列を返したら書かない。途中で落ちても壊れたファイルが残らないよう、一時ファイルへ書いてから入れ替える。
    /// </summary>
    public static void Update(string path, Func<string?, string?> change)
    {
        using var turn = Enter(path);
        var current = ReadCurrent(path);
        if (change(current) is { } next && next != current)
            Replace(path, next);
    }

    private static string? ReadCurrent(string path)
        => File.Exists(path) ? Retry(() => File.ReadAllText(path)) : null;

    private static void Replace(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        // 設定をリンクで別の場所（dotfiles など）に置いている人のリンクを、ただのファイルに変えない。
        var target = File.Exists(path) ? File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path : path;
        var temporary = $"{target}.{Environment.ProcessId}-{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, text, Utf8);
            Retry(() => { File.Move(temporary, target, overwrite: true); return true; });
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>ミューテックスを知らない相手（ウイルス対策・同期ソフト・人のエディタ）が一瞬掴んでいることがある。</summary>
    private static T Retry<T>(Func<T> action)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return action(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 5)
            {
                Thread.Sleep(20);
            }
        }
    }

    private sealed class Turn : IDisposable
    {
        private readonly Mutex _mutex;
        private readonly bool _owned;

        public Turn(string path)
        {
            var key = Path.GetFullPath(path).ToUpperInvariant();
            _mutex = new Mutex(false, @"Local\sk0ya.Loomo.File." + Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(key)))[..32]);
            try { _owned = _mutex.WaitOne(Patience); }
            catch (AbandonedMutexException) { _owned = true; }   // 持ったまま落ちた。中身は入れ替え式なので壊れていない
        }

        public void Dispose()
        {
            if (_owned) _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
    }
}
