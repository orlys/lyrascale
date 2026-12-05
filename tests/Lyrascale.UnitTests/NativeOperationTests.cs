namespace Lyrascale.UnitTests;

using Lyrascale.Definitions;
using Lyrascale.Interop;

using System.Buffers;

public sealed class NativeOperationTests
{
    [Fact]
    public async Task Complete_WhenUnpinThrows_FaultsOperation()
    {
        // Arrange
        using var memory = new ThrowingUnpinMemory();
        var operation = new NativeOperation(
            objectName: "Connection",
            isDisposed: delegate
            {
                return false;
            },
            cancellationToken: CancellationToken.None);
        var running = operation.RunAsync(StartSucceeds, memory.Pin());

        // Act
        // In production this is called from the native callback, where an escaping exception terminates the process
        var escaped = Record.Exception(delegate
        {
            operation.Complete(NativeAbi.Ok, 1, null);
        });
        var exception = await Record.ExceptionAsync(async delegate
        {
            await running.WaitAsync(TimeSpan.FromSeconds(5));
        });

        // Assert
        Assert.Null(escaped);
        Assert.IsType<InvalidOperationException>(exception);
    }

    private static int StartSucceeds(nint state, out long operation, out nint error)
    {
        operation = 1;
        error = nint.Zero;
        return NativeAbi.Ok;
    }

    private sealed class ThrowingUnpinMemory : MemoryManager<byte>
    {
        public override Span<byte> GetSpan()
        {
            return [];
        }

        public override unsafe MemoryHandle Pin(int elementIndex = 0)
        {
            return new MemoryHandle(null, pinnable: this);
        }

        public override void Unpin()
        {
            throw new InvalidOperationException("unpin failure");
        }

        protected override void Dispose(bool disposing)
        {
        }
    }
}