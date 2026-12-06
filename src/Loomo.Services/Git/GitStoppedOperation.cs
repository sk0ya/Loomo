using System;
using System.IO;

namespace sk0ya.Loomo.Services;

/// <summary>git が途中で止めている操作（衝突などで人の手を待っている）。</summary>
public enum GitStoppedOperation
{
    None,
    Rebase,
    /// <summary><c>git am</c>（メールのパッチの適用）。リベースと同じ <c>rebase-apply/</c> を使うが、続け方は <c>am --continue</c>。</summary>
    ApplyMailbox,
    Merge,
    /// <summary><c>git merge --squash</c>。<c>MERGE_HEAD</c> を作らず <c>SQUASH_MSG</c> だけが残るので、<c>merge --continue</c> は効かない。</summary>
    SquashMerge,
    CherryPick,
    Revert,
}

/// <summary>止まっている操作の読み分け。Git ペインの帯（<see cref="GitStatusSnapshot"/>）と
/// リポジトリの帯の札（§40.6）の両方がここを通る——二つの見方を食い違わせない。</summary>
public static class GitStoppedOperations
{
    /// <summary><paramref name="gitDirectory"/>（<c>.git</c>、ワークツリーならそのワークツリーの git ディレクトリ）の印から読む。</summary>
    public static GitStoppedOperation Detect(string gitDirectory)
    {
        try
        {
            if (Directory.Exists(Path.Combine(gitDirectory, "rebase-merge")))
                return GitStoppedOperation.Rebase;
            var apply = Path.Combine(gitDirectory, "rebase-apply");
            if (Directory.Exists(apply))
                // git 自身（git-prompt.sh）と同じ見分け方：am は applying、rebase --apply は rebasing を置く
                return File.Exists(Path.Combine(apply, "applying"))
                    ? GitStoppedOperation.ApplyMailbox
                    : GitStoppedOperation.Rebase;
            if (File.Exists(Path.Combine(gitDirectory, "MERGE_HEAD"))) return GitStoppedOperation.Merge;
            if (File.Exists(Path.Combine(gitDirectory, "CHERRY_PICK_HEAD"))) return GitStoppedOperation.CherryPick;
            if (File.Exists(Path.Combine(gitDirectory, "REVERT_HEAD"))) return GitStoppedOperation.Revert;
            if (File.Exists(Path.Combine(gitDirectory, "SQUASH_MSG"))) return GitStoppedOperation.SquashMerge;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        return GitStoppedOperation.None;
    }

    /// <summary>飛ばせる（今の 1 つを捨てて次へ進める）操作か。マージは 1 回きりなので飛ばせない。</summary>
    public static bool CanSkip(GitStoppedOperation operation) => operation
        is GitStoppedOperation.Rebase or GitStoppedOperation.ApplyMailbox
        or GitStoppedOperation.CherryPick or GitStoppedOperation.Revert;
}
