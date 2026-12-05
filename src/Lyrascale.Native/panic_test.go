// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import (
	"net"
	"testing"
)

type panickingListener struct{ net.Listener }

func (panickingListener) Accept() (net.Conn, error) { panic("accept") }
func (panickingListener) Close() error              { return nil }

func TestListenerLoopTurnsPanicIntoError(t *testing.T) {
	l := newListener(nil, panickingListener{})
	l.loop()
	select {
	case <-l.done:
	default:
		t.Fatal("listener is still open; a pending accept would never complete")
	}
	if l.err == nil {
		t.Fatal("err is nil; the host would see a normal close")
	}
}

func TestCloseDetachedRecoversPanic(t *testing.T) {
	// A nil tsnet.Server makes Close panic.
	(&server{}).closeDetached("")
}
