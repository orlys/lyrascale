namespace Lyrascale.Definitions;

/// <summary>C ABI constants of the native library <c>lyrascale_native</c></summary>
internal static class NativeAbi
{
    /// <summary>The name of the native library, without the platform prefix or file extension</summary>
    /// <remarks>
    /// The runtime loads <c>lyrascale_native.dll</c>, <c>liblyrascale_native.so</c>, or
    /// <c>liblyrascale_native.dylib</c> depending on the platform. The name is part of the ABI: the
    /// <c>AssemblyName</c> in <c>Lyrascale.Native.goproj</c> and the package's <c>runtimes/</c> both use it,
    /// so rename them together
    /// </remarks>
    public const string LibraryName = "lyrascale_native";

    /// <summary>The status code that a native function returns on success</summary>
    /// <remarks>
    /// The values of the other status codes match <see cref="TailscaleErrorCode"/>. Out parameters can be read
    /// only when this value is returned; an asynchronous function also calls back only when it returns this
    /// value, and then exactly once
    /// </remarks>
    public const int Ok = 0;
}