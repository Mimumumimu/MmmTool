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
/// <param name="OtherBranchNames">今のブランチのほかの手元のブランチの名前</param>
/// <param name="RemoteDeletedBranchNames">今のブランチも含めて、サーバーで削除された手元のブランチの名前。</param>
public sealed record GitSavedStatus(
    string? Branch,
    int? ChangedFiles,
    int? Ahead,
    int? Behind,
    DateTimeOffset? LastCommitAt,
    string? LastCommitSubject,
    string? ContainingBranch,
    bool IsPinnedByParent,
    IReadOnlyList<string>? OtherBranchNames = null,
    IReadOnlyList<string>? RemoteDeletedBranchNames = null)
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
            status.IsPinnedByParent,
            status.OtherBranchNames,
            status.RemoteDeletedBranchNames);
    }

    /// <summary>読み取った状態の形に戻す</summary>
    /// <returns>状態</returns>
    public GitRepositoryStatus ToStatus()
        => new(Branch, Ahead, Behind, LastCommitAt, LastCommitSubject, ContainingBranch, IsPinnedByParent, OtherBranchNames, RemoteDeletedBranchNames);

    /// <summary>控えの中身が同じかを調べる</summary>
    /// <param name="other">比べる相手</param>
    /// <returns>全部の項目が同じなら true</returns>
    /// <remarks>レコードの比較はブランチの一覧を中身で比べないので、別に比べる。</remarks>
    public bool IsSameAs(GitSavedStatus? other)
        => other is not null
            && this with { OtherBranchNames = other.OtherBranchNames, RemoteDeletedBranchNames = other.RemoteDeletedBranchNames } == other
            && (OtherBranchNames ?? []).SequenceEqual(other.OtherBranchNames ?? [])
            && (RemoteDeletedBranchNames ?? []).SequenceEqual(other.RemoteDeletedBranchNames ?? []);
}
