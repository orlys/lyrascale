namespace Lyrascale.IntegrationTests;

/// <summary>The .NET GC and hardware exceptions must keep working after the Go runtime loads</summary>
/// <remarks>A failure crashes the whole test process</remarks>
[Collection(TailnetCollection.Name)]
public sealed class RuntimeTests
{
    private readonly TailnetFixture _fixture;

    public RuntimeTests(TailnetFixture fixture)
    {
        _fixture = fixture;
    }

    // The GC must interrupt running threads: pure computation, memory allocation, native library calls, and
    // very short-lived threads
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

    // Interleaved on the same thread: handling one kind of exception must not affect the other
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
            // Ownership of hardware exceptions switches before and after a native library call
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

    // The signal the GC uses to suspend threads must not land on the alternate stack: while .NET handles a
    // NullReferenceException, a signal frame it still needs is there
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

    // A hardware fault in Go code must become a panic in Go and must not go to .NET: .NET would handle it on
    // the goroutine's small stack and corrupt other goroutines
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