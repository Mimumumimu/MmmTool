using MmmSdk.Core.Components.Paths;
using MmmSdk.WinUI.Components.Notifications;
using MmmSdk.WinUI.Components.Tray;
using MmmTool.Links.Core;

namespace MmmTool.Links;

/// <summary>トレイメニューの「リンク」</summary>
/// <param name="links">リンクメニューの構成</param>
/// <param name="opener">パスを開く処理</param>
/// <param name="notifications">通知ダイアログの表示 (リンクを開けなかったことを知らせる)</param>
/// <remarks>リンク編集ページで保存した構成を階層メニューにする</remarks>
public sealed class LinkTrayMenuSource(LinkMenuService links, IPathOpener opener, INotificationDialogService notifications) : ITrayMenuSource
{
    /// <inheritdoc />
    public IReadOnlyList<TrayMenuItem> GetItems()
    {
        IReadOnlyList<TrayMenuItem> children = links.LoadError is not null
            ? (TrayMenuItem[])[TrayMenuItem.Disabled("Links.json を読み込めません (リンク画面で確認してください)")]
            : links.Current?.Items is { Count: > 0 } items
                ? (TrayMenuItem[])[.. items.Select(ToMenuItem)]
                : (TrayMenuItem[])[TrayMenuItem.Disabled("リンクはまだありません")];

        return (TrayMenuItem[])[TrayMenuItem.Submenu("リンク", children)];
    }

    /// <summary>リンクを開く</summary>
    /// <param name="name">リンクの表示名</param>
    /// <param name="path">開くパス</param>
    /// <returns>開く処理の完了を表すタスク</returns>
    /// <remarks>
    /// パスが存在しない・開けない (<see cref="PathOpenException"/>)ときは通知ダイアログで知らせる。
    /// それ以外の失敗はバグとして、アプリの安全網が受ける。
    /// </remarks>
    private async Task OpenAsync(string name, string path)
    {
        try
        {
            await opener.OpenAsync(path);
        }
        catch (PathOpenException ex)
        {
            notifications.Show($"リンクを開けません: {name}", ex.Message);
        }
    }

    /// <summary>区切り線は区切り線に子要素があればサブメニューにパスがあれば開く項目にどれでもなければ押せない項目にする</summary>
    /// <param name="node">リンクメニューの要素</param>
    /// <returns>トレイメニューの項目</returns>
    /// <remarks>
    /// 中身が空のフォルダも開く先が無いので押せない項目として出す
    /// 種類は <see cref="LinkNode.ResolveKind"/> で決める
    /// </remarks>
    private TrayMenuItem ToMenuItem(LinkNode node)
    {
        if (node.ResolveKind() == LinkNodeKind.Separator)
        {
            return TrayMenuItem.Separator;
        }
        if (node.Children is { Count: > 0 } children)
        {
            return TrayMenuItem.Submenu(node.Name, (TrayMenuItem[])[.. children.Select(ToMenuItem)]);
        }
        if (node.ResolveKind() == LinkNodeKind.Link && !string.IsNullOrWhiteSpace(node.Path))
        {
            var path = node.Path;
            return TrayMenuItem.Command(node.Name, () => OpenAsync(node.Name, path));
        }
        return TrayMenuItem.Disabled(node.Name);
    }
}
