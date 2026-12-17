using CommunityToolkit.Mvvm.ComponentModel;
using MmmSdk.Core.Components.Storage;
using MmmSdk.Core.Utilities;
using MmmSdk.WinUI.Components.Errors;
using MmmTool.Shell;

namespace MmmTool.Features.Settings.General;

/// <summary>メインウィンドウの設定の ViewModel</summary>
public sealed partial class MainWindowSettingsViewModel : ObservableObject
{
    /// <summary>メインウィンドウの設定</summary>
    private readonly MainWindowSettingsService _settings;

    /// <summary>音声機器を眠らせない無音の出力の設定</summary>
    private readonly AudioKeepAliveSettingsService _audioSettings;

    /// <summary>保存済みの値を入れている最中か</summary>
    /// <remarks>
    /// true の間は値の変更で保存しない。
    /// 読み込んだだけの値で、設定ファイルを書き換えないため。
    /// </remarks>
    private bool _isInitializing;

    /// <summary>画面に出すエラー</summary>
    /// <remarks>保存に失敗したとき</remarks>
    public ErrorState Error { get; } = new();

    /// <summary>設定を変更できるか</summary>
    /// <remarks>設定ファイルを読めなかったときは上書きして消さないよう、変更させない。</remarks>
    public bool IsEditable { get; }

    /// <summary>起動時にメイン画面を開くか</summary>
    /// <remarks>変わったら即保存する</remarks>
    [ObservableProperty]
    public partial bool OpenOnStartup { get; set; }

    /// <summary>× ボタンの動きの選択肢の名前</summary>
    /// <remarks><see cref="CloseButtonAction"/> の値の順</remarks>
    public IReadOnlyList<string> CloseButtonActionNames { get; } = (string[])["トレイに残る", "終了する"];

    /// <summary>選んでいる × ボタンの動きの位置</summary>
    /// <remarks>
    /// <see cref="CloseButtonActionNames"/> の添字
    /// 変わったら即保存する
    /// </remarks>
    [ObservableProperty]
    public partial int CloseButtonActionIndex { get; set; }

    /// <summary>音声機器を眠らせないよう無音を流し続けるか</summary>
    /// <remarks>変わったら即保存し、すぐに始める・止める。</remarks>
    [ObservableProperty]
    public partial bool KeepAudioDeviceAwake { get; set; }

    /// <summary>保存済みの値を読み込んで表示する</summary>
    /// <param name="settings">メインウィンドウの設定</param>
    /// <param name="audioSettings">音声機器を眠らせない無音の出力の設定</param>
    public MainWindowSettingsViewModel(MainWindowSettingsService settings, AudioKeepAliveSettingsService audioSettings)
    {
        _settings = settings;
        _audioSettings = audioSettings;
        _isInitializing = true;
        OpenOnStartup = settings.OpenOnStartup;
        CloseButtonActionIndex = (int)settings.CloseButtonAction;
        KeepAudioDeviceAwake = audioSettings.IsEnabled;
        _isInitializing = false;
        IsEditable = !settings.IsReadOnly;
    }

    /// <summary>値が変わったら保存する</summary>
    /// <param name="value">変更後の値</param>
    partial void OnOpenOnStartupChanged(bool value)
    {
        if (_isInitializing)
        {
            return;
        }
        SaveAsync(value).Forget();
    }

    /// <summary>選びが変わったら保存する</summary>
    /// <param name="value">変更後の位置</param>
    /// <remarks>選択を外した (-1)ときは保存しない</remarks>
    partial void OnCloseButtonActionIndexChanged(int value)
    {
        if (_isInitializing || !Enum.IsDefined((CloseButtonAction)value))
        {
            return;
        }
        SaveCloseButtonActionAsync((CloseButtonAction)value).Forget();
    }

    /// <summary>値が変わったら保存し、無音の出力を始める・止める</summary>
    /// <param name="value">変更後の値</param>
    partial void OnKeepAudioDeviceAwakeChanged(bool value)
    {
        if (_isInitializing)
        {
            return;
        }
        SaveKeepAudioDeviceAwakeAsync(value).Forget();
    }

    /// <summary>起動時にメイン画面を開くかを保存する</summary>
    /// <param name="value">保存する値</param>
    /// <returns>保存の完了を表すタスク</returns>
    /// <remarks>
    /// 保存できない状態 (設定ファイルを読めなかった)ではスイッチを無効にしてあるので、ここへは来ない。
    /// 来たら、保存されなかったことを知らせる。
    /// 保存の失敗 (ロック・権限など)は画面に出す。
    /// </remarks>
    private async Task SaveAsync(bool value)
    {
        try
        {
            if (await _settings.SetOpenOnStartupAsync(value))
            {
                Error.Clear();
            }
            else
            {
                Error.Show("設定を読み込めなかったため、変更を保存できませんでした。");
            }
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>× ボタンを押したときの動きを保存する</summary>
    /// <param name="value">保存する値</param>
    /// <returns>保存の完了を表すタスク</returns>
    /// <remarks>失敗の扱いは <see cref="SaveAsync"/> と同じ</remarks>
    private async Task SaveCloseButtonActionAsync(CloseButtonAction value)
    {
        try
        {
            if (await _settings.SetCloseButtonActionAsync(value))
            {
                Error.Clear();
            }
            else
            {
                Error.Show("設定を読み込めなかったため、変更を保存できませんでした。");
            }
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }

    /// <summary>無音を流し続けるかを保存し、すぐに始める・止める</summary>
    /// <param name="value">保存する値</param>
    /// <returns>保存と、始める・止める処理の完了を表すタスク。</returns>
    /// <remarks>失敗の扱いは <see cref="SaveAsync"/> と同じ</remarks>
    private async Task SaveKeepAudioDeviceAwakeAsync(bool value)
    {
        try
        {
            if (await _audioSettings.SetEnabledAsync(value))
            {
                Error.Clear();
            }
            else
            {
                Error.Show("設定を読み込めなかったため、変更を保存できませんでした。");
            }
        }
        catch (DataFileException ex)
        {
            Error.Show(ex.Message);
        }
    }
}
