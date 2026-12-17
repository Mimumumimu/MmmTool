namespace MmmTool.WorkItems;

/// <summary>作業管理のダイアログを開く</summary>
public interface IWorkItemDialogService
{
    /// <summary>移動先のグループか案件を選ぶダイアログを開く</summary>
    /// <param name="destinations">
    /// 選べる移動先で、選んでいる案件と、その中のグループ。
    /// 木の順。
    /// </param>
    /// <returns>
    /// 選ばれた移動先
    /// キャンセルなら null
    /// </returns>
    Task<Move.MoveDestination?> PickDestinationAsync(IReadOnlyList<Move.MoveDestination> destinations);

    /// <summary>行に付けるリンクを編集するダイアログを開き、閉じるまで待つ</summary>
    /// <param name="rowName">リンクを付ける行の名前</param>
    /// <param name="links">今のリンク</param>
    /// <param name="save">
    /// 保存の処理。
    /// 入力の誤りがあればメッセージを返し、ダイアログは閉じない。
    /// </param>
    /// <returns>ダイアログが閉じるまでの待機を表すタスク</returns>
    Task EditLinksAsync(string rowName, IReadOnlyList<Core.WorkLink> links, Func<IReadOnlyList<Core.WorkLink>, Task<string?>> save);

    /// <summary>案件の管理のウィンドウを開き、閉じるまで待つ</summary>
    /// <returns>ウィンドウが閉じるまでの待機を表すタスク</returns>
    Task ShowProjectManagerAsync();

    /// <summary>作業報告のウィンドウを開き、閉じるまで待つ</summary>
    /// <param name="reportDate">報告日の初期値 (作業管理で開いている日)</param>
    /// <returns>ウィンドウが閉じるまでの待機を表すタスク</returns>
    Task ShowReportAsync(DateOnly reportDate);
}
