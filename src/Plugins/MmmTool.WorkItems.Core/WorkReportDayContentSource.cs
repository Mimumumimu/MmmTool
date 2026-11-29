using MmmTool.CodeMaster.Core;
using MmmTool.DayContent.Core;

namespace MmmTool.WorkItems.Core;

/// <summary>作業報告を日ごとの内容として提供する</summary>
/// <param name="repository">作業管理の保存先</param>
/// <remarks>
/// ノートの画面に出す。
/// 文は <see cref="WorkReportBuilder"/> が作る。
/// 作業報告の窓と同じ形で、期間の終わりが報告日、始まりが実績の開始日。
/// 選択肢のキーは作業報告の窓が覚える設定のキーと同じにして、選択を共有する。
/// 作業報告の窓の「保留を表示」はここには出さず、保留は常に出す。
/// </remarks>
public class WorkReportDayContentSource(IWorkItemRepository repository) : IDayContentSource
{
    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <summary>内容が変わったことを知らせる</summary>
    /// <remarks>変わったことを知れる派生クラスだけが呼ぶ</remarks>
    protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>「実績に時間を出す」の選択を残す設定のキー</summary>
    public const string ShowHoursKey = "WorkItems.Report.ShowHours";

    /// <summary>「進捗度表示」の選択を残す設定のキー</summary>
    public const string ShowProgressKey = "WorkItems.Report.ShowProgress";

    /// <summary>報告に出す案件の並び順</summary>
    /// <remarks>
    /// 基底は番号の順。
    /// この PC の並び順を持つ派生クラスが、差し替える。
    /// Web 版のサーバーは、利用者の PC の設定を読めないので、番号の順のまま。
    /// </remarks>
    protected virtual WorkProjectOrder ProjectOrder => WorkProjectOrder.Default;

    /// <inheritdoc />
    public string Key => "WorkReport";

    /// <inheritdoc />
    public string Title => "作業報告";

    /// <summary>作業管理の機能のキー</summary>
    /// <remarks>
    /// 設定ファイルにも使う
    /// <c>WorkItemsFeature.Key</c> はこの値を使う
    /// </remarks>
    public const string WorkItemsFeatureKey = "WorkItems";

    /// <inheritdoc />
    public string? FeatureKey => WorkItemsFeatureKey;

    /// <inheritdoc />
    public int? FeatureNo => CodeFeatures.WorkItems;

    /// <inheritdoc />
    public IReadOnlyList<DayContentOption> Options { get; } =
    [
        new DayContentOption(ShowProgressKey, "進捗度表示", true),
        new DayContentOption(ShowHoursKey, "実績に時間を出す", false),
    ];

    /// <inheritdoc />
    public async Task<DateOnly> GetDefaultFromAsync(DateOnly to, CancellationToken cancellationToken = default)
        => await repository.GetLatestRecordedDateAsync(to, cancellationToken).ConfigureAwait(false) ?? to.AddDays(-1);

    /// <inheritdoc />
    public Task<IReadOnlyList<int>> GetPeopleAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
        => repository.GetReportPeopleAsync(from, to, cancellationToken);

    /// <inheritdoc />
    public async Task<string> GetTextAsync(DateOnly from, DateOnly to, int? userId, IReadOnlyDictionary<string, bool> options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var data = await repository.LoadReportAsync(from, to, userId, cancellationToken).ConfigureAwait(false);
        return WorkReportBuilder.Build(
            data,
            from,
            to,
            options.GetValueOrDefault(ShowHoursKey, false),
            options.GetValueOrDefault(ShowProgressKey, true),
            showOnHold: true,
            ProjectOrder);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<int, string>> GetTextsAsync(
        DateOnly from, DateOnly to, IReadOnlyCollection<int> userIds, IReadOnlyDictionary<string, bool> options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        ArgumentNullException.ThrowIfNull(options);
        var reports = await repository.LoadReportsAsync(from, to, userIds, cancellationToken).ConfigureAwait(false);
        var showHours = options.GetValueOrDefault(ShowHoursKey, false);
        var showProgress = options.GetValueOrDefault(ShowProgressKey, true);
        var order = ProjectOrder;
        return reports.ToDictionary(report => report.Key, report => WorkReportBuilder.Build(report.Value, from, to, showHours, showProgress, showOnHold: true, order));
    }
}
