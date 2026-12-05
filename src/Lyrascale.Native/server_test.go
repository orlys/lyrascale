// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import (
	"testing"

	"tailscale.com/tsnet"
)

// The C# tests cover ephemeral nodes; C# sets the directory of every other node.
func TestDefaultDirRejectsNodeThatIsNotEphemeral(t *testing.T) {
	s := &server{ts: &tsnet.Server{Hostname: "myapp"}}

	if _, err := s.defaultDir(); err == nil {
		t.Fatal("defaultDir() for a node that is not ephemeral succeeded")
	}
}
