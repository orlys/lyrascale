namespace Lyrascale.IntegrationTests;

/// <summary>The number of handles that each native handle table currently holds</summary>
public sealed record NativeHandleCounts
{
    public required long Servers { get; set; }

    public required long Listeners { get; set; }

    public required long Connections { get; set; }

    public required long UdpSockets { get; set; }

    public required long Operations { get; set; }
}