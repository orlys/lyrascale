namespace Lyrascale.UnitTests;

using Lyrascale.Definitions;
using Lyrascale.Interop;

public sealed class NativeResultTests
{
    [Fact]
    public void CreateException_WhenOk_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var status = NativeAbi.Ok;

        // Act
        var exception = Record.Exception(delegate
        {
            NativeResult.CreateException(status, null, "Server", false, default);
        });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(exception);
    }

    [Fact]
    public void CreateException_WhenCanceled_ReturnsOperationCanceledWithToken()
    {
        // Arrange
        using var source = new CancellationTokenSource();
        source.Cancel();

        // Act
        var exception = NativeResult.CreateException(
            status: 5,
            message: "canceled",
            objectName: "Server",
            disposed: false,
            cancellationToken: source.Token);

        // Assert
        var canceled = Assert.IsType<OperationCanceledException>(exception);
        Assert.Equal(source.Token, canceled.CancellationToken);
    }

    [Fact]
    public void CreateException_WhenInvalidHandle_ReturnsObjectDisposed()
    {
        // Arrange
        var status = (int)TailscaleErrorCode.InvalidHandle;

        // Act
        var exception = NativeResult.CreateException(status, "gone", "Server", false, default);

        // Assert
        var disposed = Assert.IsType<ObjectDisposedException>(exception);
        Assert.Equal("Server", disposed.ObjectName);
    }

    [Fact]
    public void CreateException_WhenClosedAndDisposed_ReturnsObjectDisposed()
    {
        // Arrange
        var status = (int)TailscaleErrorCode.Closed;

        // Act
        var exception = NativeResult.CreateException(
            status,
            message: "closed",
            objectName: "Connection",
            disposed: true,
            cancellationToken: default);

        // Assert
        Assert.IsType<ObjectDisposedException>(exception);
    }

    [Fact]
    public void CreateException_WhenClosedButNotDisposed_ReturnsTailscaleExceptionWithClosed()
    {
        // Arrange
        var status = (int)TailscaleErrorCode.Closed;

        // Act
        var exception = NativeResult.CreateException(
            status,
            message: "closed",
            objectName: "Connection",
            disposed: false,
            cancellationToken: default);

        // Assert
        var tailscale = Assert.IsType<TailscaleException>(exception);
        Assert.Equal(TailscaleErrorCode.Closed, tailscale.ErrorCode);
    }

    [Fact]
    public void CreateException_WhenFailed_KeepsNativeMessage()
    {
        // Arrange
        var status = (int)TailscaleErrorCode.Failed;

        // Act
        var exception = NativeResult.CreateException(
            status,
            message: "dial tcp: refused",
            objectName: "Server",
            disposed: false,
            cancellationToken: default);

        // Assert
        var tailscale = Assert.IsType<TailscaleException>(exception);
        Assert.Equal(TailscaleErrorCode.Failed, tailscale.ErrorCode);
        Assert.Equal("dial tcp: refused", tailscale.Message);
    }

    [Fact]
    public void CreateException_WhenStatusUnknown_ReturnsInternalErrorMentioningStatus()
    {
        // Arrange
        var status = 99;

        // Act
        var exception = NativeResult.CreateException(status, null, "Server", false, default);

        // Assert
        var tailscale = Assert.IsType<TailscaleException>(exception);
        Assert.Equal(TailscaleErrorCode.InternalError, tailscale.ErrorCode);
        Assert.Contains("99", tailscale.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ThrowIfFailed_WhenFailed_Throws()
    {
        // Arrange
        var status = (int)TailscaleErrorCode.Failed;

        // Act
        var exception = Record.Exception(delegate
        {
            NativeResult.ThrowIfFailed(status, "boom", "Server", false);
        });

        // Assert
        Assert.IsType<TailscaleException>(exception);
    }
}