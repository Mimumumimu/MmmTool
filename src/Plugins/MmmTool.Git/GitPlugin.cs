using Microsoft.Extensions.DependencyInjection;
using MmmSdk.Core.Components.Features;
using MmmSdk.WinUI.Components.Pages;
using MmmTool.Git.Core;
using MmmTool.Git.Core.Json;
using MmmTool.Git.Main;

namespace MmmTool.Git;

/// <summary>Git 管理の入口</summary>
/// <remarks>ページと監視フォルダの保存先を登録する</remarks>
public sealed class GitPlugin : IFeaturePlugin
{
    /// <inheritdoc />
    public void Register(IServiceCollection services)
    {
        services.AddFeature(GitFeature.Key, GitFeature.DisplayName);

        // 保存先
        services.AddSingleton<IGitSettingsRepository, JsonGitSettingsRepository>();

        services.AddTransient<GitViewModel>();
        services.AddNavigationPage<GitPage>(GitFeature.DisplayName, "", NavigationArea.Top, GitFeature.Key);
    }
}
