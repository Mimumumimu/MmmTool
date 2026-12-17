using MmmSdk.Core.Components.Features;
using MmmSdk.Core.Utilities;

namespace MmmTool.Git;

/// <summary>Git 管理の起動時の準備</summary>
/// <param name="provider">ViewModel の持ち主</param>
public sealed class GitStartup(GitViewModelProvider provider) : IStartupTask
{
    /// <inheritdoc />
    /// <remarks>サーバーの応答を待つと起動が遅れるので、完了を待たない。</remarks>
    public Task StartAsync()
    {
        provider.ViewModel.OpenAsync().Forget();
        return Task.CompletedTask;
    }
}
