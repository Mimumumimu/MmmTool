namespace MmmTool.Git.Core;

/// <summary>監視フォルダの階層の 1 件</summary>
public sealed class GitTreeNode
{
    /// <summary>1 件を作る</summary>
    /// <param name="name">表示する名前</param>
    /// <param name="path">フォルダのフルパス</param>
    public GitTreeNode(string name, string path)
    {
        Name = name;
        Path = path;
    }

    /// <summary>表示する名前</summary>
    /// <remarks>一番上の監視フォルダはフルパス</remarks>
    public string Name { get; }

    /// <summary>フォルダのフルパス</summary>
    public string Path { get; }

    /// <summary>Git リポジトリか</summary>
    public bool IsRepository { get; private set; }

    /// <summary>下の階層</summary>
    public List<GitTreeNode> Children { get; } = [];

    /// <summary>見つけたリポジトリから階層を作る</summary>
    /// <param name="root">監視フォルダ</param>
    /// <param name="repositories">監視フォルダの中で見つけたリポジトリ</param>
    /// <returns>監視フォルダを一番上にした階層</returns>
    /// <remarks>
    /// リポジトリまでの途中のフォルダだけを入れる
    /// 同じ段は名前の順に並べる
    /// </remarks>
    public static GitTreeNode Build(string root, IEnumerable<string> repositories)
    {
        var top = new GitTreeNode(root, root);
        foreach (var repository in repositories.Order(StringComparer.OrdinalIgnoreCase))
        {
            var node = top;
            var relative = System.IO.Path.GetRelativePath(root, repository);
            if (relative != ".")
            {
                foreach (var name in relative.Split(System.IO.Path.DirectorySeparatorChar))
                {
                    var child = node.Children.Find(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (child is null)
                    {
                        child = new GitTreeNode(name, System.IO.Path.Combine(node.Path, name));
                        node.Children.Add(child);
                    }
                    node = child;
                }
            }
            node.IsRepository = true;
        }
        return top;
    }
}
