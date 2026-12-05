namespace Lyrascale.Interop;

using System.Globalization;
using System.Net;

/// <summary>原生層位址字串與 .NET 位址型別之間的轉換</summary>
internal static class AddressParser
{
    public static IReadOnlyList<IPAddress> ParseIPAddresses(string text)
    {
        if (text is not { Length: > 0 })
        {
            return [];
        }
        var parts = text.Split(
            separator: ",",
            options: StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var addresses = new IPAddress[parts.Length];
        for (var index = 0; index < parts.Length; index++)
        {
            addresses[index] = IPAddress.Parse(parts[index]);
        }
        return addresses;
    }

    public static IPEndPoint? ParseEndPoint(string? text)
    {
        if (IPEndPoint.TryParse(text ?? string.Empty, out var endPoint))
        {
            return endPoint;
        }
        return null;
    }

    public static string FormatHostPort(string host, int port)
    {
        if (host.Contains(':', StringComparison.Ordinal) && !host.StartsWith('['))
        {
            // 沒有方括號的 IPv6 位址：補上，否則 host:port 無法分辨
            return string.Create(CultureInfo.InvariantCulture, $"[{host}]:{port}");
        }
        return string.Create(CultureInfo.InvariantCulture, $"{host}:{port}");
    }
}