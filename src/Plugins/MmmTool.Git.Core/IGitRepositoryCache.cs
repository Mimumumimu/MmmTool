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
    /// リポジトリのフォルダのフルパスの一覧
    /// 無いときと読めないときは空
    /// </returns>
    Task<IReadOnlyList<string>> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>控えを書く</summary>
    /// <param name="repositories">リポジトリのフォルダのフルパスの一覧</param>
    /// <param name="cancellationToken">キャンセルを監視するトークン</param>
    /// <returns>書き込みの完了を表すタスク</returns>
    /// <exception cref="MmmSdk.Core.Components.Storage.DataFileException">書き込みに失敗した</exception>
    Task SaveAsync(IReadOnlyList<string> repositories, CancellationToken cancellationToken = default);
}
