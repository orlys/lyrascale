//go:build testcontrol

// Copyright (c) Tailscale Inc & AUTHORS
// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

// Adapted from libtailscale's tstestcontrol: an in-process control, DERP and
// STUN server so integration tests never touch a real tailnet. Built only
// with -tags testcontrol and never shipped.

package main

/*
#include <stdint.h>
*/
import "C"

import (
	"fmt"
	"log"
	"net/http/httptest"
	"sync"
	"testing"

	"tailscale.com/envknob"
	"tailscale.com/net/netns"
	"tailscale.com/tstest/integration"
	"tailscale.com/tstest/integration/testcontrol"
	"tailscale.com/types/logger"
	"tailscale.com/version"
)

var testControl struct {
	mu      sync.Mutex
	control *testcontrol.Server
	tb      *fakeTB
}

//export lyrascale_test_control_start
func lyrascale_test_control_start(urlOut **C.char, errorOut **C.char) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if urlOut == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: url_out is NULL")
	}
	testControl.mu.Lock()
	defer testControl.mu.Unlock()
	if testControl.control != nil {
		return reject(errorOut, statusInvalidArgument,
			"lyrascale: test control is already running")
	}
	// Test nodes must never upload logs to log.tailscale.com.
	envknob.SetNoLogsNoSupport()
	// Corp#4520: don't use netns for tests (as upstream tstestcontrol does).
	netns.SetEnabled(false)
	tb := &fakeTB{}
	derpMap := integration.RunDERPAndSTUN(tb, logger.Discard, "127.0.0.1")
	control := &testcontrol.Server{DERPMap: derpMap}
	control.HTTPTestServer = httptest.NewUnstartedServer(control)
	control.HTTPTestServer.Start()
	testControl.control = control
	testControl.tb = tb
	*urlOut = C.CString(control.HTTPTestServer.URL)
	return statusOk
}

var nilPointer *int32

// lyrascale_test_nil_dereference faults in Go code, which has to become a panic.
//
//export lyrascale_test_nil_dereference
func lyrascale_test_nil_dereference() (status C.int32_t) {
	defer guard(&status, nil)()
	return C.int32_t(*nilPointer)
}

//export lyrascale_test_tailscale_version
func lyrascale_test_tailscale_version(versionOut **C.char) (status C.int32_t) {
	defer guard(&status, nil)()
	if versionOut == nil {
		return statusInvalidArgument
	}
	// The tailscale.com version linked into this library; the package version follows it.
	*versionOut = C.CString(version.Short())
	return statusOk
}

//export lyrascale_test_server_directory
func lyrascale_test_server_directory(hostname *C.char, directoryOut **C.char) (status C.int32_t) {
	defer guard(&status, nil)()
	if hostname == nil || directoryOut == nil {
		return statusInvalidArgument
	}
	name := C.GoString(hostname)
	servers.mu.Lock()
	defer servers.mu.Unlock()
	for _, s := range servers.m {
		s.mu.Lock()
		host, dir := s.ts.Hostname, s.ts.Dir
		s.mu.Unlock()
		if host == name {
			*directoryOut = C.CString(dir)
			return statusOk
		}
	}
	return statusInvalidHandle
}

//export lyrascale_test_control_stop
func lyrascale_test_control_stop() (status C.int32_t) {
	defer guard(&status, nil)()
	testControl.mu.Lock()
	defer testControl.mu.Unlock()
	if testControl.control == nil {
		return statusInvalidHandle
	}
	testControl.control.HTTPTestServer.Close()
	testControl.tb.shutdown()
	testControl.control = nil
	testControl.tb = nil
	netns.SetEnabled(true)
	return statusOk
}

//export lyrascale_test_handle_counts
func lyrascale_test_handle_counts(
	serversOut, listenersOut, connsOut, udpSocketsOut, opsOut *C.int64_t,
) (status C.int32_t) {
	defer guard(&status, nil)()
	if serversOut == nil || listenersOut == nil || connsOut == nil ||
		udpSocketsOut == nil || opsOut == nil {
		return statusInvalidArgument
	}
	*serversOut = C.int64_t(servers.len())
	*listenersOut = C.int64_t(listeners.len())
	*connsOut = C.int64_t(conns.len())
	*udpSocketsOut = C.int64_t(udpSockets.len())
	*opsOut = C.int64_t(ops.len())
	return statusOk
}

// fakeTB satisfies testing.TB for integration.RunDERPAndSTUN outside a test
// binary. Unlike upstream, failures panic (guard turns that into
// statusInternalError) instead of exiting the host process.
type fakeTB struct {
	*testing.T
	cleanups []func()
}

func (t *fakeTB) Cleanup(f func())                  { t.cleanups = append(t.cleanups, f) }
func (t *fakeTB) Error(args ...any)                 { t.Fatal(args...) }
func (t *fakeTB) Errorf(format string, args ...any) { t.Fatalf(format, args...) }
func (t *fakeTB) Fail()                             { t.Fatal("failed") }
func (t *fakeTB) FailNow()                          { t.Fatal("failed") }
func (t *fakeTB) Failed() bool                      { return false }
func (t *fakeTB) Fatal(args ...any)                 { panic(fmt.Sprint(args...)) }
func (t *fakeTB) Fatalf(format string, args ...any) { panic(fmt.Sprintf(format, args...)) }
func (t *fakeTB) Helper()                           {}
func (t *fakeTB) Log(args ...any)                   { log.Print(args...) }
func (t *fakeTB) Logf(format string, args ...any)   { log.Printf(format, args...) }
func (t *fakeTB) Name() string                      { return "lyrascale" }
func (t *fakeTB) Skip(args ...any)                  { t.Fatal("skipped") }
func (t *fakeTB) SkipNow()                          { t.Fatal("skipped") }
func (t *fakeTB) Skipf(format string, args ...any)  { t.Fatalf(format, args...) }
func (t *fakeTB) Skipped() bool                     { return false }

func (t *fakeTB) Setenv(key, value string) {
	panic("lyrascale: Setenv is not supported")
}

func (t *fakeTB) TempDir() string {
	panic("lyrascale: TempDir is not supported")
}

func (t *fakeTB) shutdown() {
	for _, cleanup := range t.cleanups {
		cleanup()
	}
}
