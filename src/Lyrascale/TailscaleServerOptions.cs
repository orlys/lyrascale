namespace Lyrascale;

/// <summary>Options used to create a <see cref="TailscaleServer"/></summary>
/// <remarks>
/// The options are written to the native layer only when the node is created; changing this object afterwards
/// does not affect nodes that already exist
/// </remarks>
public sealed class TailscaleServerOptions
{
    private const int MAX_HOSTNAME_LENGTH = 63;

    /// <summary>The node's state directory, which holds the node's private key</summary>
    /// <remarks>
    /// When <see langword="null"/>, an <see cref="Ephemeral"/> node creates a temporary directory that only the
    /// current user can access when it starts, and deletes it after tsnet shuts down; the directory is left
    /// behind if the process crashes. Other nodes use <c>lyrascale/</c> plus the lowercase
    /// <see cref="Hostname"/> under the local application data directory: <c>%LocalAppData%</c> on Windows,
    /// <c>$XDG_DATA_HOME</c> or <c>~/.local/share</c> on Linux, and <c>~/Library/Application Support</c> on macOS
    /// </remarks>
    public string? StateDirectory { get; set; }

    /// <summary>The host name reported to the control server, which is the node's device name on the tailnet</summary>
    /// <remarks>
    /// Can contain only ASCII letters, digits, and hyphens, can be at most 63 characters, and cannot start or end
    /// with a hyphen. When <see cref="StateDirectory"/> is not set, it also names the state directory, so different
    /// applications of the same user need different names
    /// </remarks>
    public required string Hostname { get; set; } = default!;

    /// <summary>The auth key used to register the node</summary>
    /// <remarks>
    /// Not used when the node already has saved state. When <see langword="null"/>, tsnet reads the environment
    /// variable <c>TS_AUTHKEY</c> or <c>TS_AUTH_KEY</c> instead, and also reads <c>TS_CLIENT_SECRET</c>.
    /// An OAuth client secret requires <c>AdvertiseTags</c>, which this package cannot set, so when
    /// <c>TS_CLIENT_SECRET</c> is in the environment, starting fails even if there is saved state
    /// </remarks>
    public string? AuthKey { get; set; }

    /// <summary>The control server URL</summary>
    /// <remarks>
    /// When <see langword="null"/>, tsnet reads the environment variable <c>TS_CONTROL_URL</c> instead, and uses
    /// the Tailscale default only if that is not set either
    /// </remarks>
    public Uri? ControlUrl { get; set; }

    /// <summary>Whether to register as an ephemeral node</summary>
    /// <remarks>
    /// The node logs out when it shuts down. <see cref="AuthKey"/> must also be an ephemeral auth key for the
    /// device to be removed from the tailnet; with a regular auth key, the device stays in the list with an
    /// expired key
    /// </remarks>
    public bool Ephemeral { get; set; }

    /// <summary>A delegate that receives tsnet logs</summary>
    /// <remarks>
    /// When <see langword="null"/>, logs are discarded. The delegate is called sequentially on a background thread
    /// and may call the same node; when more than 1024 entries are backed up, new entries are discarded;
    /// exceptions thrown by the delegate are ignored
    /// </remarks>
    public Action<string>? Log { get; set; }

    /// <summary>Whether to upload tsnet logs to Tailscale (log.tailscale.com)</summary>
    /// <remarks>
    /// Defaults to <see langword="false"/>. tsnet can only disable uploading for the whole process: once any node
    /// in the process that does not enable it has started, no node uploads anymore, and uploading cannot be
    /// turned back on. The environment variable <c>TS_NO_LOGS_NO_SUPPORT=true</c> also disables uploading. When
    /// the tailnet requires network flow logs, nodes with uploading disabled are stopped
    /// </remarks>
    public bool UploadLogs { get; set; }

    internal void Validate()
    {
        if (StateDirectory is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(StateDirectory, nameof(StateDirectory));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(Hostname, nameof(Hostname));
        if (!IsDnsLabel(Hostname))
        {
            throw new ArgumentException(
                "Hostname can contain only ASCII letters, digits, and hyphens, can be at most 63 characters, and cannot start or end with a hyphen",
                nameof(Hostname));
        }
        if (AuthKey is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(AuthKey, nameof(AuthKey));
        }
        if (ControlUrl is { IsAbsoluteUri: false })
        {
            throw new ArgumentException("ControlUrl must be an absolute URL", nameof(ControlUrl));
        }
    }

    // Returns null for an ephemeral node without a state directory; the native layer then creates a temporary one
    internal string? ResolveStateDirectory()
    {
        if (StateDirectory is not null || Ephemeral)
        {
            return StateDirectory;
        }
        // DoNotVerify: returns the path even if the directory does not exist yet; tsnet creates it on start
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (root.Length == 0)
        {
            // An empty string would make Path.Combine return a relative path, putting the private key in the
            // working directory
            throw new InvalidOperationException("Cannot find the current user's local application data directory; set StateDirectory");
        }
        return Path.Combine(root, "lyrascale", Hostname.ToLowerInvariant());
    }

    // Used to name the state directory, so it cannot contain path characters
    private static bool IsDnsLabel(string value)
    {
        if (value.Length > MAX_HOSTNAME_LENGTH || value[0] == '-' || value[^1] == '-')
        {
            return false;
        }
        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-')
            {
                return false;
            }
        }
        return true;
    }
}