using System.Text.Json.Serialization;
using MmmSdk.Core.Components.Git;
using MmmSdk.Core.Components.Storage;

namespace MmmTool.Git.Core.Json;

/// <summary>Git の機能の JSON 読み書き用のシリアライザ設定</summary>
[JsonSerializable(typeof(GitSettings))]
[JsonSerializable(typeof(GitRepositoryList))]
[JsonSerializable(typeof(List<GitChange>))]
internal sealed partial class GitJsonContext : JsonSerializerContext
{
    /// <summary>手で読み書きしやすい形の設定</summary>
    public static GitJsonContext Readable { get; } = new(ReadableJsonOptions.Create());
}
