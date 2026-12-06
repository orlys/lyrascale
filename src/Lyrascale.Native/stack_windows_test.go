// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

//go:build amd64 && testcontrol

package main

import "testing"

// .NET's APC callback returns as soon as it sees that the thread is not in managed code; 1 KB is ample for it
const dotnetApcCallbackBytes = 1024

func TestStackReserveHoldsApcFrame(t *testing.T) {
	frame := apcFrameBytes()
	if frame < 0 {
		t.Skip("this Windows has no special user-mode APC, so .NET does not use one")
	}
	reserve := runtimeStackSystem()
	t.Logf("special user-mode APC frame: %d bytes; goroutine stack reserve: %d bytes", frame, reserve)
	if frame+dotnetApcCallbackBytes > reserve {
		t.Fatalf("an APC that lands on a goroutine stack needs %d bytes, more than the %d that the runtime reserves: "+
			"raise stackSystem in internal/stackoverlay", frame+dotnetApcCallbackBytes, reserve)
	}
}
