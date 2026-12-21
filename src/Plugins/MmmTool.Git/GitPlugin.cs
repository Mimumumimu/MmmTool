using Microsoft.Extensions.DependencyInjection;
using MmmSdk.Core.Components.Features;
using MmmSdk.WinUI.Components.Pages;
using MmmTool.Git.Core;
using MmmTool.Git.Core.Json;
using MmmTool.Git.Main;

namespace MmmTool.Git;

/// <summary>Git 管理の入口</summary>
/// <remarks>ページ・起動時の確認・監視フォルダの保存先を登録する</remarks>
public sealed class GitPlugin : IFeaturePlugin
{
    /// <inheritdoc />
    public void Register(IServiceCollection services)
    {
        services.AddFeature(GitFeature.Key, GitFeature.DisplayName);

        // 保存先
        services.AddSingleton<IGitSettingsRepository, JsonGitSettingsRepository>();
        // 前回見つけたリポジトリの一覧の控え (消しても作り直される)
        services.AddSingleton<IGitRepositoryCache, JsonGitRepositoryCache>();

        services.AddSingleton<GitViewModelProvider>();
        services.AddStartupTask<GitStartup>(GitFeature.Key);
        services.AddNavigationPage<GitPage>(GitFeature.DisplayName, "", NavigationArea.Top, GitFeature.Key, canDetach: true);
    }
}
