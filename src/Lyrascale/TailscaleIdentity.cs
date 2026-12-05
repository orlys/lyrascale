namespace Lyrascale;

using System.Text.Json;

/// <summary>tailnet 位址背後的節點與使用者，由 <see cref="TailscaleServer.WhoIsAsync"/> 取得</summary>
/// <remarks>
/// ponytail: 沒有帶 ACL grants 給的 capability（上游 <c>WhoIsResponse.CapMap</c>）；要依 capability 授權時再加
/// </remarks>
public sealed record TailscaleIdentity
{
    /// <summary>節點的 MagicDNS 完整名稱，結尾有句點，例如 <c>laptop.example.ts.net.</c></summary>
    public required string NodeName { get; set; } = default!;

    /// <summary>節點的 ACL tag，例如 <c>tag:web</c></summary>
    /// <remarks>沒有 tag 時為空清單</remarks>
    public required IReadOnlyList<string> Tags { get; set; } = default!;

    /// <summary>節點擁有者的登入名稱，例如 <c>alice@example.com</c></summary>
    /// <remarks>有 tag 的節點不屬於個人，這裡是 control server 給的代表帳號</remarks>
    public required string LoginName { get; set; } = default!;

    /// <summary>節點擁有者的顯示名稱</summary>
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
        return element.GetString() ?? throw new JsonException("WhoIs 回應的字串欄位不能是 null");
    }
}