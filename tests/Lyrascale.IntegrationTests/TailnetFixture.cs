namespace Lyrascale.IntegrationTests;

using System.Globalization;
using System.Net;
using System.Net.Sockets;

/// <summary>處理序內 control server 加上兩個已上線的 ephemeral 節點</summary>
public sealed class TailnetFixture : IAsyncLifetime
{
    public string Root { get; } = Path.Combine(
        path1: Path.GetTempPath(),
        path2: "lyrascale-tests",
        path3: Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));

    public Uri ControlUrl { get; private set; } = default!;

    public TailscaleServer First { get; private set; } = default!;

    public TailscaleServer Second { get; private set; } = default!;

    public IPAddress FirstAddress { get; private set; } = IPAddress.None;

    public async Task InitializeAsync()
    {
        ControlUrl = TestControl.Start();
        First = CreateServer("first");
        Second = CreateServer("second");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await Task.WhenAll(First.UpAsync(timeout.Token), Second.UpAsync(timeout.Token));
        FirstAddress = First.GetIPAddresses().First(IsIPv4);
    }

    public TailscaleServer CreateServer(string hostname, Uri? controlUrl = null, Action<string>? log = null)
    {
        return new TailscaleServer(new TailscaleServerOptions
        {
            StateDirectory = Path.Combine(Root, hostname),
            Hostname = hostname,
            ControlUrl = controlUrl ?? ControlUrl,
            Ephemeral = true,
            Log = log,
        });
    }

    // xunit v2 只經由 IAsyncLifetime 釋放測試固件，所以這個型別不實作 IAsyncDisposable
    public Task DisposeAsync()
    {
        First.Dispose();
        Second.Dispose();
        TestControl.Stop();
        var counts = TestControl.HandleCounts();
        DeleteDirectory(Root);
        if (counts is not { Servers: 0, Listeners: 0, Connections: 0, UdpSockets: 0, Operations: 0 })
        {
            // 有原生控制代碼沒釋放：某個測試沒有 Dispose 自己建立的節點、接聽程式或連線
            throw new InvalidOperationException($"原生 handle 沒有全部釋放：{counts}");
        }
        return Task.CompletedTask;
    }

    private static bool IsIPv4(IPAddress address)
    {
        return address.AddressFamily == AddressFamily.InterNetwork;
    }

    /// <summary>盡力刪除狀態目錄</summary>
    public static void DeleteDirectory(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // Windows 上 tsnet 的檔案可能還沒釋放；暫存目錄留著不影響結果
        }
        catch (UnauthorizedAccessException)
        {
            // 同上
        }
    }
}