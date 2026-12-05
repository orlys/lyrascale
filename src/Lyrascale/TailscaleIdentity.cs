namespace Lyrascale;

using System.Text.Json;

/// <summary>
/// The node and user behind a tailnet address, obtained from <see cref="TailscaleServer.WhoIsAsync"/>
/// </summary>
/// <remarks>
/// ponytail: does not include the capabilities granted by ACL grants (upstream <c>WhoIsResponse.CapMap</c>);
/// add them when authorization by capability is needed
/// </remarks>
public sealed record TailscaleIdentity
{
    /// <summary>
    /// The node's fully qualified MagicDNS name, with a trailing dot, for example <c>laptop.example.ts.net.</c>
    /// </summary>
    public required string NodeName { get; set; } = default!;

    /// <summary>The node's ACL tags, for example <c>tag:web</c></summary>
    /// <remarks>An empty list when the node has no tags</remarks>
    public required IReadOnlyList<string> Tags { get; set; } = default!;

    /// <summary>The login name of the node's owner, for example <c>alice@example.com</c></summary>
    /// <remarks>
    /// A tagged node does not belong to a person; this is the representative account that the control server
    /// provides
    /// </remarks>
    public required string LoginName { get; set; } = default!;

    /// <summary>The display name of the node's owner</summary>
    public required string DisplayName { get; set; } = default!;

    internal static TailscaleIdentity FromJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var tags = root.GetProperty("tags");
        return new TailscaleIdentity
        {
            NodeName = GetString(root.GetProperty("nodeName")),
            Tags = tags.ValueKind == JsonValueKind.Null
                ? []
                : [.. tags.EnumerateArray().Select(GetString)],
            LoginName = GetString(root.GetProperty("loginName")),
            DisplayName = GetString(root.GetProperty("displayName")),
        };
    }

    private static string GetString(JsonElement element)
    {
        return element.GetString() ?? throw new JsonException("A string field in the WhoIs response cannot be null");
    }
}