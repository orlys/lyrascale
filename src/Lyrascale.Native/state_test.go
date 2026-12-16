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

// Fails when an upgrade of tailscale.com adds a state, so that the automatic upgrade does not publish without it.
func TestNodeStateCoversEveryIpnState(t *testing.T) {
	for backend := ipn.State(0); ; backend++ {
		name, ok := stateName(backend)
		if parsed, known := ipn.StateFromString(name); !ok || !known || parsed != backend {
			if backend <= ipn.Running {
				t.Fatalf("state %d has no name; the enumeration no longer works", backend)
			}
			return
		}
		if backend == ipn.InUseOtherUser {
			continue
		}
		if _, err := nodeState(name); err != nil {
			t.Errorf("tailscale.com has state %q, which nodeState does not map", name)
		}
	}
}

// stateName is the name of backend, or false past the last state, where String indexes out of range.
func stateName(backend ipn.State) (name string, ok bool) {
	defer func() {
		if recover() != nil {
			ok = false
		}
	}()
	return backend.String(), true
}

func TestNodeStateRejectsUnknownState(t *testing.T) {
	// InUseOtherUser comes only from a shared tailscaled; a tsnet node never reports it.
	for _, backend := range []string{ipn.InUseOtherUser.String(), "Paused", ""} {
		if _, err := nodeState(backend); err == nil {
			t.Errorf("nodeState(%q) succeeded; an unknown state must not reach C#", backend)
		}
	}
}
