using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Services;

/// <summary>Git ペインの「進行中の操作」の帯の文言（純関数）。続行・中止で実際に何が起きるかをツールチップに書く。</summary>
public static class GitStoppedOperationText
{
    public static string Label(GitStoppedOperation operation) => operation switch
    {
        GitStoppedOperation.Rebase => "リベースが進行中です（コンフリクトを解消してください）",
        GitStoppedOperation.ApplyMailbox => "パッチの適用（git am）が途中で止まっています（コンフリクトを解消してください）",
        GitStoppedOperation.Merge => "マージが進行中です（コンフリクトを解消してください）",
        GitStoppedOperation.SquashMerge => "スカッシュマージの途中です（コンフリクトを解消してから「続行」でコミットします）",
        GitStoppedOperation.CherryPick => "チェリーピックが進行中です（コンフリクトを解消してください）",
        GitStoppedOperation.Revert => "リバートが進行中です（コンフリクトを解消してください）",
        _ => "",
    };

    public static string ContinueToolTip(GitStoppedOperation operation) => operation switch
    {
        GitStoppedOperation.Rebase => "解消した内容で次へ進みます（git rebase --continue）",
        GitStoppedOperation.ApplyMailbox => "解消した内容でこのパッチを当て、次のパッチへ進みます（git am --continue）",
        GitStoppedOperation.Merge => "解消した内容でマージコミットを作ります（git merge --continue）",
        GitStoppedOperation.SquashMerge => "git が用意したメッセージで 1 つのコミットにします（git commit --no-edit）。メッセージを書きたいときは、コミット欄から普通にコミットしてください",
        GitStoppedOperation.CherryPick => "解消した内容でコミットし、次へ進みます（git cherry-pick --continue）",
        GitStoppedOperation.Revert => "解消した内容で打ち消しコミットを作り、次へ進みます（git revert --continue）",
        _ => "",
    };

    public static string SkipToolTip(GitStoppedOperation operation) => operation switch
    {
        GitStoppedOperation.Rebase => "このコミットを捨てて次へ進みます（git rebase --skip）",
        GitStoppedOperation.ApplyMailbox => "このパッチを当てずに次へ進みます（git am --skip）",
        GitStoppedOperation.CherryPick => "このコミットを取り込まずに次へ進みます（git cherry-pick --skip）",
        GitStoppedOperation.Revert => "このコミットを打ち消さずに次へ進みます（git revert --skip）",
        _ => "",
    };

    public static string AbortToolTip(GitStoppedOperation operation) => operation switch
    {
        GitStoppedOperation.Rebase => "リベースをやめて、始める前に戻ります（git rebase --abort）",
        GitStoppedOperation.ApplyMailbox => "パッチの適用をやめて、始める前に戻ります（git am --abort）",
        GitStoppedOperation.Merge => "マージをやめて、始める前に戻ります（git merge --abort）",
        GitStoppedOperation.SquashMerge => "取り込んだ変更を戻します。マージと関わりのない作業ツリーの変更は残ります（git reset --merge）",
        GitStoppedOperation.CherryPick => "チェリーピックをやめて、始める前に戻ります（git cherry-pick --abort）",
        GitStoppedOperation.Revert => "リバートをやめて、始める前に戻ります（git revert --abort）",
        _ => "",
    };
}
