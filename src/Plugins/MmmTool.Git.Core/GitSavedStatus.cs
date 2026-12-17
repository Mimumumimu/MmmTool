using MmmSdk.Core.Components.Git;

namespace MmmTool.Git.Core;

/// <summary>控えに残すリポジトリの状態</summary>
/// <remarks>保存するファイルの形が共有部品の型の変更に引きずられないよう、別の型にする。</remarks>
/// <param name="Branch">今のブランチ名</param>
/// <param name="ChangedFiles">
/// 未コミットのファイルの数
/// まだ読めていなければ null
/// </param>
/// <param name="Ahead">未送信のコミットの数</param>
/// <param name="Behind">取り込んでいないコミットの数</param>
/// <param name="LastCommitAt">最後のコミットの日時</param>
/// <param name="LastCommitSubject">最後のコミットの件名</param>
/// <param name="ContainingBranch">今のコミットを含むリモートのブランチ名</param>
/// <param name="IsPinnedByParent">親のリポジトリが指定したコミットか</param>
public sealed record GitSavedStatus(
    string? Branch,
    int? ChangedFiles,
    int? Ahead,
    int? Behind,
    DateTimeOffset? LastCommitAt,
    string? LastCommitSubject,
    string? ContainingBranch,
    bool IsPinnedByParent)
{
    /// <summary>読み取った状態から作る</summary>
    /// <param name="status">読み取った状態</param>
    /// <returns>控えに残す状態</returns>
    public static GitSavedStatus From(GitRepositoryStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return new(
            status.Branch,
            null,
            status.Ahead,
            status.Behind,
            status.LastCommitAt,
            status.LastCommitSubject,
            status.ContainingBranch,
            status.IsPinnedByParent);
    }

    /// <summary>読み取った状態の形に戻す</summary>
    /// <returns>状態</returns>
    public GitRepositoryStatus ToStatus()
        => new(Branch, Ahead, Behind, LastCommitAt, LastCommitSubject, ContainingBranch, IsPinnedByParent);
}
