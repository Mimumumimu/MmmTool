using MmmSdk.Core.Components.Hosting;
using MmmSdk.Core.Components.Storage;

namespace MmmTool.Git.Core.Json;

/// <summary>リポジトリの一覧の控えの JSON 保存</summary>
/// <remarks>保存先は <c>Cache</c> のフォルダ</remarks>
public sealed class JsonGitRepositoryCache : IGitRepositoryCache
{
    /// <summary>保存先のファイル名</summary>
    private const string FileName = "GitRepositories.json";

    /// <summary>JSON ファイルの読み書き</summary>
    private readonly JsonFileStore _store;

    /// <summary>控えを作る</summary>
    /// <param name="environment">
    /// アプリの置き場
    /// <c>Cache</c> のフォルダーを使う
    /// </param>
    public JsonGitRepositoryCache(AppEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _store = new JsonFileStore(environment.CacheDirectory);
    }

    /// <inheritdoc />
    public async Task<GitRepositoryList> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _store.ReadAsync(FileName, GitJsonContext.Readable.GitRepositoryList, cancellationToken).ConfigureAwait(false);
            // 中身がパスでない要素と、空の要素は捨てる
            return new GitRepositoryList
            {
                Repositories = result.Value?.Repositories?.Where(p => p is not null && Path.IsPathFullyQualified(p)).ToList() ?? [],
                Statuses = result.Value?.Statuses?.Where(p => p.Value is not null).ToDictionary() ?? [],
            };
        }
        catch (DataFileException)
        {
            // 控えが読めなくても、探し直せば作れる
            return new GitRepositoryList();
        }
    }

    /// <inheritdoc />
    public Task SaveAsync(GitRepositoryList list, CancellationToken cancellationToken = default)
        => _store.WriteAsync(FileName, list, GitJsonContext.Readable.GitRepositoryList, cancellationToken);
}
