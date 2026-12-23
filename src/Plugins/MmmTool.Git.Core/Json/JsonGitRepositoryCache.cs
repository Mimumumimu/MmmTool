using System.Security.Cryptography;
using System.Text;
using MmmSdk.Core.Components.Git;
using MmmSdk.Core.Components.Hosting;
using MmmSdk.Core.Components.Storage;

namespace MmmTool.Git.Core.Json;

/// <summary>リポジトリの一覧の控えの JSON 保存</summary>
/// <remarks>保存先は <c>Cache</c> のフォルダ</remarks>
public sealed class JsonGitRepositoryCache : IGitRepositoryCache
{
    /// <summary>保存先のファイル名</summary>
    private const string FileName = "GitRepositories.json";

    /// <summary>未コミットの一覧を置くフォルダの名前</summary>
    private const string ChangesFolderName = "GitChanges";

    /// <summary>JSON ファイルの読み書き</summary>
    private readonly JsonFileStore _store;

    /// <summary>未コミットの一覧を置くフォルダ</summary>
    private readonly string _changesDirectory;

    /// <summary>未コミットの一覧の読み書き</summary>
    /// <remarks>1 つの変化で全部を書き直さないよう、リポジトリごとに 1 ファイルにする。</remarks>
    private readonly JsonFileStore _changes;

    /// <summary>控えを作る</summary>
    /// <param name="environment">
    /// アプリの置き場
    /// <c>Cache</c> のフォルダーを使う
    /// </param>
    public JsonGitRepositoryCache(AppEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        _store = new JsonFileStore(environment.CacheDirectory);
        _changesDirectory = Path.Combine(environment.CacheDirectory, ChangesFolderName);
        _changes = new JsonFileStore(_changesDirectory);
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
                Sizes = result.Value?.Sizes ?? [],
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

    /// <inheritdoc />
    public async Task<IReadOnlyList<GitChange>?> LoadChangesAsync(string repository, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _changes.ReadAsync(ChangesFileName(repository), GitJsonContext.Readable.ListGitChange, cancellationToken).ConfigureAwait(false);
            return result.Value?.Where(c => c?.Path is not null).ToList();
        }
        catch (DataFileException)
        {
            // 控えが読めなくても、読み直せば作れる
            return null;
        }
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(string repository, IReadOnlyList<GitChange> changes, CancellationToken cancellationToken = default)
        => _changes.WriteAsync(ChangesFileName(repository), [.. changes], GitJsonContext.Readable.ListGitChange, cancellationToken);

    /// <inheritdoc />
    public void RemoveChangesExcept(IReadOnlyCollection<string> repositories)
    {
        var keep = repositories.Select(ChangesFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(_changesDirectory))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(_changesDirectory, "*.json").Where(f => !keep.Contains(Path.GetFileName(f))))
            {
                File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 残っても読まれないだけで、次に消し直す
        }
    }

    /// <summary>リポジトリの一覧の控えのファイル名を返す</summary>
    /// <param name="repository">リポジトリのフォルダのパス</param>
    /// <returns>パスのハッシュの名前</returns>
    /// <remarks>パスはファイル名に使えない文字を含むため</remarks>
    private static string ChangesFileName(string repository)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(repository.ToUpperInvariant()))) + ".json";
}
