using MmmSdk.Core.Components.Git;

namespace MmmTool.Git.Core;

/// <summary>前回見つけたリポジトリの一覧の控え</summary>
/// <remarks>
/// 探し直せば作れるデータなので、消しても作り直される置き場 (<c>Cache</c>)に置く。
/// 控えが読めないときは控えなしで動く。
/// </remarks>
public interface IGitRepositoryCache
{
    /// <summary>控えを読む</summary>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>
    /// 控えの内容
    /// 無いときと読めないときは空
    /// </returns>
    Task<GitRepositoryList> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>控えを書く</summary>
    /// <param name="list">控えの内容</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>書き込みの完了を表すタスク</returns>
    /// <exception cref="MmmSdk.Core.Components.Storage.DataFileException">書き込みに失敗した</exception>
    Task SaveAsync(GitRepositoryList list, CancellationToken cancellationToken = default);

    /// <summary>1 つのリポジトリの未コミットの一覧の控えを読む</summary>
    /// <param name="repository">リポジトリのフォルダのパス</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>
    /// 控えの一覧
    /// 無いときと読めないときは null
    /// </returns>
    Task<IReadOnlyList<GitChange>?> LoadChangesAsync(string repository, CancellationToken cancellationToken = default);

    /// <summary>1 つのリポジトリの未コミットの一覧の控えを書く</summary>
    /// <param name="repository">リポジトリのフォルダのパス</param>
    /// <param name="changes">未コミットの一覧</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>書き込みの完了を表すタスク</returns>
    /// <exception cref="MmmSdk.Core.Components.Storage.DataFileException">書き込みに失敗した</exception>
    Task SaveChangesAsync(string repository, IReadOnlyList<GitChange> changes, CancellationToken cancellationToken = default);

    /// <summary>残すリポジトリ以外の未コミットの一覧の控えを消す</summary>
    /// <param name="repositories">残すリポジトリのフォルダのパス</param>
    /// <remarks>
    /// 消せないファイルは残す
    /// ディスクへ触れるので UI スレッドの外で呼ぶ
    /// </remarks>
    void RemoveChangesExcept(IReadOnlyCollection<string> repositories);
}
