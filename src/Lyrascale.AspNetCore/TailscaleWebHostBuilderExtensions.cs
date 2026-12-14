namespace Lyrascale;

using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using System.Net;

/// <summary>Serves an ASP.NET Core application on the tailnet</summary>
public static class TailscaleWebHostBuilderExtensions
{
    /// <summary>
    /// Makes Kestrel listen on <paramref name="port"/> of the node's tailnet addresses, and registers
    /// <paramref name="server"/> as a singleton service
    /// </summary>
    /// <remarks>
    /// <para>
    /// The application starts the node if needed and does not wait for login. The caller still owns
    /// the node: dispose it after the application stops.
    /// </para>
    /// <para>
    /// Like any endpoint configured in code, this replaces the URLs from <c>ASPNETCORE_URLS</c>,
    /// <c>--urls</c>, and <c>launchSettings.json</c>. Call it again to listen on more tailnet ports,
    /// and add other endpoints with <c>ConfigureKestrel</c>.
    /// </para>
    /// <para>
    /// <c>HttpContext.Connection.RemoteIpAddress</c> is the caller's tailnet address; pass it to
    /// <see cref="TailscaleServer.WhoIsAsync"/> to find the node and user behind it.
    /// </para>
    /// </remarks>
    /// <param name="builder">The web host builder, such as <c>WebApplicationBuilder.WebHost</c></param>
    /// <param name="server">The node to listen on</param>
    /// <param name="port">The TCP port, from 1 to 65535</param>
    /// <returns><paramref name="builder"/></returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="server"/> is null</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="port"/> is out of range</exception>
    public static IWebHostBuilder UseTailnet(this IWebHostBuilder builder, TailscaleServer server, int port)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);
        return builder
            .ConfigureServices(services =>
            {
                services.TryAddSingleton(server);
                services.TryAddEnumerable(
                    ServiceDescriptor.Singleton<IConnectionListenerFactory, TailnetConnectionListenerFactory>());
            })
            .ConfigureKestrel(options => options.Listen(new TailnetEndPoint(server, port)));
    }
}