namespace Lyrascale.IntegrationTests;

/// <summary>原生端各對照表目前持有的控制代碼數</summary>
public sealed record NativeHandleCounts
{
    public required long Servers { get; set; }

    public required long Listeners { get; set; }

    public required long Connections { get; set; }

    public required long UdpSockets { get; set; }

    public required long Operations { get; set; }
}