// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import (
	"testing"

	"tailscale.com/ipn"
)

func TestNodeStateMapsEveryKnownState(t *testing.T) {
	want := map[ipn.State]int64{
		ipn.NoState:          nodeStateNoState,
		ipn.NeedsLogin:       nodeStateNeedsLogin,
		ipn.NeedsMachineAuth: nodeStateNeedsMachineAuth,
		ipn.Stopped:          nodeStateStopped,
		ipn.Starting:         nodeStateStarting,
		ipn.Running:          nodeStateRunning,
	}
	for backend, value := range want {
		got, err := nodeState(backend.String())
		if err != nil || got != value {
			t.Errorf("nodeState(%q) = %d, %v; want %d", backend, got, err, value)
		}
	}
}

func TestNodeStateRejectsUnknownState(t *testing.T) {
	// InUseOtherUser comes only from a shared tailscaled; a tsnet node never reports it.
	for _, backend := range []string{ipn.InUseOtherUser.String(), "Paused", ""} {
		if _, err := nodeState(backend); err == nil {
			t.Errorf("nodeState(%q) succeeded; an unknown state must not reach C#", backend)
		}
	}
}
