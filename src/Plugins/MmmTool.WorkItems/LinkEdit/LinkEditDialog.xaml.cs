using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MmmSdk.Core.Components.Storage;
using MmmSdk.WinUI.Components.Dialogs;
using MmmTool.WorkItems.Core;

namespace MmmTool.WorkItems.LinkEdit;

/// <summary>行に付けるリンクを編集するダイアログ</summary>
/// <remarks>
/// 名前・パスの行を足す・消す・並べ替える
/// 保存先に書くのは「保存」を押したときだけ
/// </remarks>
public sealed partial class LinkEditDialog : ContentDialog
{
    /// <summary>ファイル選択</summary>
    private readonly IFilePickerService _filePicker;

    /// <summary>フォルダ選択</summary>
    private readonly IFolderPickerService _folderPicker;

    /// <summary>編集中の行</summary>
    private readonly ObservableCollection<LinkEditRow> _rows = [];

    /// <summary>保存の処理</summary>
    private Func<IReadOnlyList<WorkLink>, Task<string?>>? _save;

    /// <summary>ダイアログを作る</summary>
    /// <param name="filePicker">ファイル選択</param>
    /// <param name="folderPicker">フォルダ選択</param>
    public LinkEditDialog(IFilePickerService filePicker, IFolderPickerService folderPicker)
    {
        _filePicker = filePicker;
        _folderPicker = folderPicker;
        InitializeComponent();
        LinkList.ItemsSource = _rows;
    }

    /// <summary>名前の欄の最大の長さ</summary>
    public static int NameMaxLength => WorkItemLimits.LinkNameMaxLength;

    /// <summary>パスの欄の最大の長さ</summary>
    public static int PathMaxLength => WorkItemLimits.LinkMaxLength;

    /// <summary>ダイアログを開き、閉じるまで待つ</summary>
    /// <param name="rowName">リンクを付ける行の名前</param>
    /// <param name="links">今のリンク</param>
    /// <param name="save">
    /// 保存の処理。
    /// 入力の誤りがあればメッセージを返し、ダイアログは閉じない。
    /// </param>
    /// <returns>ダイアログが閉じるまでの待機を表すタスク</returns>
    public async Task EditAsync(string rowName, IReadOnlyList<WorkLink> links, Func<IReadOnlyList<WorkLink>, Task<string?>> save)
    {
        _save = save;
        RowNameText.Text = rowName;
        foreach (var link in links)
        {
            _rows.Add(new LinkEditRow { Name = link.Name, Path = link.Path });
        }

        // 1 件も無いときは、すぐ入力できるように空の行を出す (空のまま保存した行は捨てる)
        if (_rows.Count == 0)
        {
            _rows.Add(new LinkEditRow());
        }

        await ShowAsync();
    }

    /// <summary>「保存」で保存し、失敗したら閉じずに理由を出す</summary>
    /// <param name="sender">ダイアログ</param>
    /// <param name="args">押した操作の情報</param>
    private async void OnSaveClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            var error = await _save!((WorkLink[])[.. _rows.Select(row => new WorkLink(row.Path, row.Name))]);
            if (error is not null)
            {
                ShowError(error);
                args.Cancel = true;
            }
        }
        catch (DataFileException ex)
        {
            ShowError(ex.Message);
            args.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>保存できない理由を出す</summary>
    /// <param name="message">理由</param>
    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }

    /// <summary>空の行を足して、見える位置へ送る</summary>
    /// <param name="sender">押したボタン</param>
    /// <param name="e">イベントの情報</param>
    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        var row = new LinkEditRow();
        _rows.Add(row);
        LinkList.ScrollIntoView(row);
    }

    /// <summary>行を一覧から外す</summary>
    /// <param name="sender">押したボタン</param>
    /// <param name="e">イベントの情報</param>
    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LinkEditRow row })
        {
            _rows.Remove(row);
        }
    }

    /// <summary>ファイルを選んでパスに入れる</summary>
    /// <param name="sender">押した項目</param>
    /// <param name="e">イベントの情報</param>
    private async void OnBrowseFileClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LinkEditRow row } && await _filePicker.PickFileAsync() is { } path)
        {
            row.Path = path;
        }
    }

    /// <summary>フォルダーを選んでパスに入れる</summary>
    /// <param name="sender">押した項目</param>
    /// <param name="e">イベントの情報</param>
    private async void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: LinkEditRow row } && await _folderPicker.PickFolderAsync(row.Path) is { } path)
        {
            row.Path = path;
        }
    }
}
