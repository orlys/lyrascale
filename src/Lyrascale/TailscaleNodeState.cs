namespace Lyrascale;

/// <summary>The node's current state</summary>
/// <remarks>
/// The native layer maps each tsnet state to one of these members; the values cross the native boundary, so new
/// members can only be added at the end
/// </remarks>
public enum TailscaleNodeState
{
    /// <summary>The node has not started yet</summary>
    NoState = 1,

    /// <summary>
    /// Login is required; without an auth key or saved state, the login URL is written to the log
    /// </summary>
    NeedsLogin = 2,

    /// <summary>The tailnet has device approval turned on, and the node is waiting for an admin to approve it</summary>
    NeedsMachineAuth = 3,

    /// <summary>
    /// Logged in but not connected, for example because the tailnet requires network flow logs and the node does
    /// not upload logs
    /// </summary>
    Stopped = 4,

    /// <summary>Logged in and connecting</summary>
    Starting = 5,

    /// <summary>Connected to the tailnet</summary>
    Running = 6,
}