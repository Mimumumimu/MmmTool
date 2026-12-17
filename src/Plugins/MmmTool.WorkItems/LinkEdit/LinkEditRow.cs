using CommunityToolkit.Mvvm.ComponentModel;

namespace MmmTool.WorkItems.LinkEdit;

/// <summary>リンクの編集の 1 行</summary>
public sealed partial class LinkEditRow : ObservableObject
{
    /// <summary>表示名</summary>
    /// <remarks>空でもよい</remarks>
    [ObservableProperty]
    public partial string Name { get; set; } = "";

    /// <summary>URL・フォルダ・ファイルのパス</summary>
    [ObservableProperty]
    public partial string Path { get; set; } = "";
}
