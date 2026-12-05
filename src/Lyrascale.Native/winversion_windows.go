// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import "github.com/dblohm7/wingoes"

// wingoes panics on its first Windows version query when the host exe's
// manifest does not declare Windows 10 support, as .NET apphosts do not by
// default. tsnet makes that query on its own goroutine, where it cannot be
// recovered, so it is made here first: sync.Once does not retry after a panic.
//
// ponytail: in such a host wingoes then reports build 0, so tshttpproxy leaves
// out ALLOW_AUTOCONFIG; that flag did not make WinHTTP use the PAC URL of the
// user either (Windows Server 2025, 2026-11-26). Remove
// this once wingoes or tailscale.com tolerates a missing manifest, and recheck
// the wingoes callers whenever tailscale.com is upgraded.
func init() {
	defer func() { _ = recover() }()
	wingoes.IsWin10BuildOrGreater(wingoes.Win10BuildRTM)
}
