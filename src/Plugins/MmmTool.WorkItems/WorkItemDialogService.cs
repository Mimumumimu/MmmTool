using Microsoft.Extensions.DependencyInjection;
using MmmSdk.WinUI.Components.Dialogs;
using MmmTool.WorkItems.Core;
using MmmTool.WorkItems.LinkEdit;
using MmmTool.WorkItems.Move;
using MmmTool.WorkItems.ProjectManager;
using MmmTool.WorkItems.Report;

namespace MmmTool.WorkItems;

/// <summary>作業管理のダイアログを開く</summary>
/// <param name="services">ダイアログを作る DI のサービスプロバイダー</param>
/// <param name="scopeFactory">画面ごとの DI のスコープを作る</param>
/// <param name="dialogs">ダイアログの親を決めるサービス</param>
/// <remarks>
/// ダイアログは開くたびに DI から作る。
/// UI スレッドから呼ぶ。
/// 案件の管理のウィンドウ (と ViewModel)は開くたびに作るスコープから解決し、
/// 作業報告のウィンドウも同じ。
/// 閉じたらスコープごと破棄する。
/// ルートから解決した <see cref="IDisposable"/> の Transient はアプリの終了まで DI コンテナが保持し続けるため。
/// </remarks>
public sealed class WorkItemDialogService(IServiceProvider services, IServiceScopeFactory scopeFactory, IDialogHost dialogs) : IWorkItemDialogService
{
    /// <inheritdoc />
    public Task<MoveDestination?> PickDestinationAsync(IReadOnlyList<MoveDestination> destinations)
    {
        var dialog = services.GetRequiredService<MoveDialog>();
        dialogs.Attach(dialog);
        return dialog.PickAsync(destinations);
    }

    /// <inheritdoc />
    public Task EditLinksAsync(string rowName, IReadOnlyList<WorkLink> links, Func<IReadOnlyList<WorkLink>, Task<string?>> save)
    {
        var dialog = services.GetRequiredService<LinkEditDialog>();
        dialogs.Attach(dialog);
        return dialog.EditAsync(rowName, links, save);
    }

    /// <inheritdoc />
    public async Task ShowProjectManagerAsync()
    {
        using var scope = scopeFactory.CreateScope();
        var window = scope.ServiceProvider.GetRequiredService<ProjectManagerWindow>();
        await dialogs.ShowModalAsync(window, async owner =>
        {
            await window.ShowModalAsync(owner);
            return true;
        });
    }

    /// <inheritdoc />
    public async Task ShowReportAsync(DateOnly reportDate)
    {
        using var scope = scopeFactory.CreateScope();
        var window = scope.ServiceProvider.GetRequiredService<WorkReportWindow>();
        await dialogs.ShowModalAsync(window, async owner =>
        {
            await window.ShowModalAsync(owner, reportDate);
            return true;
        });
    }
}
