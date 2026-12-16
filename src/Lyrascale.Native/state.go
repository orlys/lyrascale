// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import (
	"fmt"

	"tailscale.com/ipn"
)

// Values of TailscaleNodeState on the C# side; append only.
const (
	nodeStateNoState          = 1
	nodeStateNeedsLogin       = 2
	nodeStateNeedsMachineAuth = 3
	nodeStateStopped          = 4
	nodeStateStarting         = 5
	nodeStateRunning          = 6
)

// nodeState maps tsnet's backend state to TailscaleNodeState. A state that
// tailscale adds later fails here instead of reaching C# as an undefined enum
// value, and TestNodeStateCoversEveryIpnState fails when tailscale.com adds one.
func nodeState(backend string) (int64, error) {
	switch backend {
	case ipn.NoState.String():
		return nodeStateNoState, nil
	case ipn.NeedsLogin.String():
		return nodeStateNeedsLogin, nil
	case ipn.NeedsMachineAuth.String():
		return nodeStateNeedsMachineAuth, nil
	case ipn.Stopped.String():
		return nodeStateStopped, nil
	case ipn.Starting.String():
		return nodeStateStarting, nil
	case ipn.Running.String():
		return nodeStateRunning, nil
	}
	return 0, fmt.Errorf("lyrascale: unknown backend state %q", backend)
}
