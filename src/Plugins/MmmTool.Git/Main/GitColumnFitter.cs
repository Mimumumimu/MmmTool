using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using MmmSdk.WinUI.Controls;

namespace MmmTool.Git.Main;

/// <summary>列の幅を中身に合わせる係</summary>
/// <param name="grid">対象の表</param>
/// <remarks>
/// 見出しが全部見える幅を下限にして、いちばん長い中身まで広げる。
/// 行はページより長く生きるので、ページを隠すときと捨てるときに <see cref="Stop"/> を呼ぶ。
/// </remarks>
internal sealed class GitColumnFitter(TreeGridView grid)
{
    /// <summary>文字の左右の余白</summary>
    private const double TextPadding = 16;

    /// <summary>幅を合わせる列</summary>
    private readonly List<FitColumn> _columns = [];

    /// <summary>利用者が幅を変えた列</summary>
    /// <remarks>変えたあとは自動で直さない</remarks>
    private readonly HashSet<TreeGridColumn> _resized = [];

    /// <summary>行ごとの中身の幅</summary>
    /// <remarks>
    /// 並びは <see cref="_columns"/> と同じ
    /// 変わった行だけを測り直すために持つ
    /// </remarks>
    private readonly Dictionary<GitRow, double[]> _widths = [];

    /// <summary>測り直す行</summary>
    private readonly HashSet<GitRow> _changed = [];

    /// <summary>測定に使う部品</summary>
    /// <remarks>表のセルの文字と同じ字形で測る</remarks>
    private readonly TextBlock _measurer = new()
    {
        FontFamily = (FontFamily)Application.Current.Resources["ContentControlThemeFontFamily"],
        FontSize = (double)Application.Current.Resources["ControlContentThemeFontSize"],
    };

    /// <summary>1 行あたりに覚えておく文字の数の上限</summary>
    private const int MaxTextsPerRow = 10;

    /// <summary>測った文字の幅</summary>
    /// <remarks>
    /// 同じ文字の行が多いので、測る回数を減らすために持つ。
    /// ページを開き直したときも使うので <see cref="Stop"/> では捨てない。
    /// 日時などで増え続けないように、<see cref="Watch"/> で行の数に見合わなくなったら捨てる。
    /// </remarks>
    private readonly Dictionary<string, double> _textWidths = [];

    /// <summary>見張っている行の集まり</summary>
    private IEnumerable<GitRow>? _rows;

    /// <summary>幅の直しを予約済みか</summary>
    private bool _isQueued;

    /// <summary>幅を合わせる列を足す</summary>
    /// <param name="column">列</param>
    /// <param name="maxWidth">自動の幅の上限</param>
    /// <param name="measure">行の中身に要る幅を返す関数</param>
    public void Add(TreeGridColumn column, double maxWidth, Func<GitRow, double> measure)
    {
        // 見出しは太字なので、セルとは別の字形で測る。自分で作る見出しは、左右の余白も中に持つ
        var minWidth = column.HeaderFactory is { } create
            ? Math.Ceiling(Measure(create()))
            : Math.Ceiling(Measure(new TextBlock { Text = column.Header, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"], TextWrapping = TextWrapping.NoWrap })) + TextPadding;
        column.Width = minWidth;
        _columns.Add(new FitColumn(column, minWidth, Math.Max(minWidth, maxWidth), measure));
    }

    /// <summary>文字と左右の余白に要る幅を返す</summary>
    /// <param name="text">文字</param>
    /// <returns>
    /// 要る幅
    /// 空文字なら 0
    /// </returns>
    public double TextWidth(string text) => text.Length == 0 ? 0 : BareTextWidth(text) + TextPadding;

    /// <summary>余白を含まない文字の幅を返す</summary>
    /// <param name="text">文字</param>
    /// <returns>切り上げた幅</returns>
    public double BareTextWidth(string text)
    {
        if (!_textWidths.TryGetValue(text, out var width))
        {
            _measurer.Text = text;
            width = Math.Ceiling(Measure(_measurer));
            _textWidths[text] = width;
        }
        return width;
    }

    /// <summary>行を見張って幅を合わせる</summary>
    /// <param name="rows">閉じている階層も含めた全部の行</param>
    /// <remarks>前と同じ集まりなら何もしない</remarks>
    public void Watch(IEnumerable<GitRow> rows)
    {
        if (ReferenceEquals(rows, _rows))
        {
            return;
        }

        _rows = rows;
        var current = rows.ToHashSet();
        if (_textWidths.Count > current.Count * MaxTextsPerRow)
        {
            _textWidths.Clear();
        }
        foreach (var old in _widths.Keys.Where(row => !current.Contains(row)).ToList())
        {
            old.PropertyChanged -= OnRowChanged;
            _widths.Remove(old);
            _changed.Remove(old);
        }
        foreach (var row in current)
        {
            if (_widths.TryAdd(row, []))
            {
                row.PropertyChanged += OnRowChanged;
                _changed.Add(row);
            }
        }
        Fit();
    }

    /// <summary>行の見張りをやめる</summary>
    public void Stop()
    {
        foreach (var row in _widths.Keys)
        {
            row.PropertyChanged -= OnRowChanged;
        }
        _widths.Clear();
        _changed.Clear();
        _rows = null;
    }

    /// <summary>利用者が変えた列を自動の対象から外す</summary>
    /// <param name="column">幅を変えた列</param>
    public void Keep(TreeGridColumn column) => _resized.Add(column);

    /// <summary>自動の幅に戻す</summary>
    /// <param name="column">戻す列</param>
    public void Reset(TreeGridColumn column)
    {
        _resized.Remove(column);
        Fit();
    }

    /// <summary>行の表示が変わったら幅の直しを予約する</summary>
    /// <param name="sender">変わった行</param>
    /// <param name="e">イベントの内容</param>
    /// <remarks>続けて変わった分は 1 回にまとめる</remarks>
    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not GitRow row)
        {
            return;
        }

        _changed.Add(row);
        if (!_isQueued)
        {
            _isQueued = grid.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                _isQueued = false;
                Fit();
            });
        }
    }

    /// <summary>変わった行を測り直して列の幅を直す</summary>
    private void Fit()
    {
        // 見張りをやめたあとに予約の分が動くと、中身が無いものとして全部の列を縮めてしまう
        if (_rows is null)
        {
            return;
        }

        foreach (var row in _changed)
        {
            _widths[row] = [.. _columns.Select(c => c.Measure(row))];
        }
        _changed.Clear();

        var isChanged = false;
        for (var i = 0; i < _columns.Count; i++)
        {
            var (column, minWidth, maxWidth, _) = _columns[i];
            if (_resized.Contains(column))
            {
                continue;
            }

            var needed = _widths.Values.Select(widths => widths[i]).DefaultIfEmpty().Max();
            var width = Math.Clamp(needed, minWidth, maxWidth);
            if (Math.Abs(column.Width - width) >= 1)
            {
                column.Width = width;
                isChanged = true;
            }
        }

        if (isChanged)
        {
            grid.RefreshColumnWidths();
        }
    }

    /// <summary>部品の幅を測る</summary>
    /// <param name="element">文字か見出しの部品</param>
    /// <returns>折り返さないときの幅</returns>
    private static double Measure(UIElement element)
    {
        element.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    /// <summary>幅を合わせる列の設定</summary>
    /// <param name="Column">列</param>
    /// <param name="MinWidth">見出しが全部見える幅</param>
    /// <param name="MaxWidth">自動の幅の上限</param>
    /// <param name="Measure">行の中身に要る幅を返す関数</param>
    private sealed record FitColumn(TreeGridColumn Column, double MinWidth, double MaxWidth, Func<GitRow, double> Measure);
}
