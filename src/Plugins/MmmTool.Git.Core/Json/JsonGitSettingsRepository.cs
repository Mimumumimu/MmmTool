using MmmSdk.Core.Components.Storage;

namespace MmmTool.Git.Core.Json;

/// <summary>Git の機能の内容を JSON ファイルに保存する</summary>
/// <param name="store">JSON ファイルの読み書き</param>
public sealed class JsonGitSettingsRepository(IJsonFileStore store) : IGitSettingsRepository
{
    /// <summary>保存先のファイル名</summary>
    private const string FileName = "GitSettings.json";

    /// <inheritdoc />
    public async Task<DataLoadResult<GitSettings>> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!store.Exists(FileName))
        {
            return new(new GitSettings());
        }

        var result = await store.ReadAsync(FileName, GitJsonContext.Readable.GitSettings, cancellationToken);
        var settings = result.Value ?? new GitSettings();
        // JSON に null と書かれていたときも、空として扱う
        settings.Folders ??= [];
        settings.Excluded ??= [];
        settings.FetchedAt ??= [];
        settings.ExcludedNames ??= new GitSettings().ExcludedNames;
        return new(settings, result.RecoveryMessage);
    }

    /// <inheritdoc />
    public Task SaveAsync(GitSettings settings, CancellationToken cancellationToken = default)
        => store.WriteAsync(FileName, settings, GitJsonContext.Readable.GitSettings, cancellationToken);
}
