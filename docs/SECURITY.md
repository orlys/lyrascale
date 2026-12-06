# Security policy

Lyrascale runs a Tailscale node inside your process, so a vulnerability here can expose your
tailnet. Please report it privately instead of opening a public issue.

## Reporting a vulnerability

Use GitHub's private vulnerability reporting: on this repository's **Security** tab, choose
**Report a vulnerability**. Include the package version, the operating system and architecture,
and the steps to reproduce.

A vulnerability in Tailscale itself (`tailscale.com`) belongs to Tailscale: report it to
[security@tailscale.com](mailto:security@tailscale.com).

## Supported versions

Only the latest version on nuget.org receives fixes. Older versions are unlisted when a new
version is published.