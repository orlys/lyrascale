namespace Lyrascale.IntegrationTests;

/// <summary>載入 Go 執行階段之後，.NET 的 GC 與硬體例外仍要正常</summary>
/// <remarks>出錯時整個測試處理序會崩潰</remarks>
[Collection(TailnetCollection.Name)]
public sealed class RuntimeTests
{
    private readonly TailnetFixture _fixture;

    public RuntimeTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    // GC 要中斷執行中的執行緒：純運算、配置記憶體、呼叫原生程式庫，以及生命週期很短的執行緒
    [Fact]
    public void Collect_WhileThreadsRun_Completes()
    {
        // Arrange
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var token = stop.Token;
        Action[] work = [Compute, Allocate, CallNative, StartThread];
        var threads = work
            .Concat(work)
            .Select(action =>
            {
                return new Thread(delegate ()
                {
                    while (!token.IsCancellationRequested)
                    {
                        action();
                    }
                });
            })
            .ToArray();

        // Act
        foreach (var thread in threads)
        {
            thread.Start();
        }
        while (!token.IsCancellationRequested)
        {
            GC.Collect(0, GCCollectionMode.Forced, blocking: true);
        }

        // Assert
        Assert.All(threads, static thread =>
        {
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        });
    }

    // 同一個執行緒交錯發生：其中一種例外處理完之後，不能影響另一種
    [Fact]
    public void HardwareExceptions_OnSameThread_AreCaught()
    {
        // Arrange
        var zero = _fixture.Root.Length - _fixture.Root.Length;
        var missing = zero == 0 ? null : _fixture.Root;
        var caught = default(int);

        // Act
        for (var i = 0; i < 100; i++)
        {
            // 呼叫原生程式庫前後，硬體例外的歸屬會切換
            _fixture.First.GetIPAddresses();
            try
            {
                caught += 1 / zero;
            }
            catch (DivideByZeroException)
            {
                caught++;
            }
            try
            {
                caught += missing!.Length;
            }
            catch (NullReferenceException)
            {
                caught++;
            }
        }

        // Assert
        Assert.Equal(200, caught);
    }

    // GC 暫停執行緒的訊號不能落在備用堆疊上：.NET 處理 NullReferenceException 時，
    // 那裡還有它要用的訊號框架
    [Fact]
    public void NullReference_WhileCollecting_IsCaught()
    {
        // Arrange
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var token = stop.Token;
        var missing = _fixture.Root is { Length: 0 } root ? root : null;
        var caught = new int[4];
        var threads = caught
            .Select((_, index) =>
            {
                return new Thread(delegate ()
                {
                    while (!token.IsCancellationRequested)
                    {
                        try
                        {
                            caught[index] += missing!.Length;
                        }
                        catch (NullReferenceException)
                        {
                            caught[index]++;
                        }
                    }
                });
            })
            .ToArray();

        // Act
        foreach (var thread in threads)
        {
            thread.Start();
        }
        while (!token.IsCancellationRequested)
        {
            GC.Collect(0, GCCollectionMode.Forced, blocking: true);
        }

        // Assert
        Assert.All(threads, static thread =>
        {
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        });
        Assert.All(caught, static count =>
        {
            Assert.True(count > 0);
        });
    }

    // Go 程式碼的硬體錯誤要由 Go 變成 panic，不能交給 .NET：它會在 goroutine 的小堆疊上處理，弄壞別的 goroutine
    [Fact]
    public async Task NilDereference_InNativeCode_IsRecovered()
    {
        // Act
        var running = Enumerable
            .Range(0, 8)
            .Select(static delegate (int _)
            {
                return Task.Run(static delegate
                {
                    return Enumerable
                        .Range(0, 200)
                        .Select(static delegate (int _)
                        {
                            return TestControl.DereferenceNil();
                        })
                        .ToArray();
                });
            });
        var statuses = await Task.WhenAll(running);

        // Assert
        Assert.All(statuses.SelectMany(static status => status), static status =>
        {
            Assert.Equal((int)TailscaleErrorCode.InternalError, status);
        });
    }

    private static void Compute()
    {
        var value = 1L;
        for (var i = 0; i < 1_000_000; i++)
        {
            value += i ^ (value >> 3);
        }
        GC.KeepAlive(value);
    }

    private static void Allocate()
    {
        var arrays = new byte[64][];
        for (var i = 0; i < 2_000; i++)
        {
            arrays[i & 63] = new byte[32];
        }
    }

    private static void StartThread()
    {
        var thread = new Thread(Compute);
        thread.Start();
        thread.Join();
    }

    private void CallNative()
    {
        _fixture.First.GetIPAddresses();
    }
}