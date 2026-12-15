using Microsoft.Extensions.DependencyInjection;
using MmmSdk.Core.Components.Features;
using MmmTool.Git.Main;

namespace MmmTool.Git;

/// <summary>起動時の確認とページで同じ ViewModel を使うための持ち主</summary>
/// <remarks>
/// ページを開く前に読み始めた結果を、ページに出すため。
/// 機能をオフにしたら捨てて、途中の処理を止める。
/// </remarks>
public sealed partial class GitViewModelProvider : IDisposable
{
    /// <summary>ViewModel を作るためのサービス</summary>
    private readonly IServiceProvider _services;

    /// <summary>機能のオン・オフ</summary>
    private readonly FeatureService _features;

    /// <summary>今の ViewModel</summary>
    private GitViewModel? _viewModel;

    /// <summary>持ち主を作る</summary>
    /// <param name="services">ViewModel を作るためのサービス</param>
    /// <param name="features">機能のオン・オフ</param>
    public GitViewModelProvider(IServiceProvider services, FeatureService features)
    {
        _services = services;
        _features = features;
        _features.Changed += OnFeatureChanged;
    }

    /// <summary>今の ViewModel</summary>
    /// <remarks>
    /// 無ければ作る。
    /// DI に登録して作ると、捨てたものをアプリの終了まで持ち続けるので、ここで作る。
    /// </remarks>
    public GitViewModel ViewModel => _viewModel ??= ActivatorUtilities.CreateInstance<GitViewModel>(_services);

    /// <summary>機能がオフになったら ViewModel を捨てる</summary>
    /// <param name="sender">機能のオン・オフ</param>
    /// <param name="featureKey">変わった機能のキー</param>
    private void OnFeatureChanged(object? sender, string featureKey)
    {
        if (featureKey == GitFeature.Key && !_features.IsEnabled(featureKey))
        {
            _viewModel?.Dispose();
            _viewModel = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _features.Changed -= OnFeatureChanged;
        _viewModel?.Dispose();
        _viewModel = null;
    }
}
