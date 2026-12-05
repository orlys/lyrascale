// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

/*
#include <stdlib.h>
#include "lyrascale.h"
*/
import "C"

import (
	"context"
	"encoding/json"
	"errors"
	"net/netip"
	"strings"
	"time"

	"tailscale.com/client/local"
	"tailscale.com/tsnet"
)

//export lyrascale_server_new
func lyrascale_server_new(serverOut *C.int64_t) (status C.int32_t) {
	defer guard(&status, nil)()
	if serverOut == nil {
		return statusInvalidArgument
	}
	*serverOut = C.int64_t(newServer().id)
	return statusOk
}

func lookupServer(handle C.int64_t, errorOut **C.char) (*server, C.int32_t) {
	s, ok := servers.get(int64(handle))
	if !ok {
		return nil, reject(errorOut, statusInvalidHandle,
			"lyrascale: unknown server %d", int64(handle))
	}
	return s, statusOk
}

func configureServer(
	handle C.int64_t,
	errorOut **C.char,
	apply func(s *server, ts *tsnet.Server),
) C.int32_t {
	s, rejected := lookupServer(handle, errorOut)
	if s == nil {
		return rejected
	}
	err := s.configure(func(ts *tsnet.Server) {
		apply(s, ts)
	})
	if err != nil {
		return reject(errorOut, statusInvalidArgument, "%s", err)
	}
	return statusOk
}

func configureString(
	handle C.int64_t,
	value *C.char,
	errorOut **C.char,
	apply func(ts *tsnet.Server, value string),
) C.int32_t {
	if value == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: value is NULL")
	}
	v := C.GoString(value)
	return configureServer(handle, errorOut, func(_ *server, ts *tsnet.Server) {
		apply(ts, v)
	})
}

//export lyrascale_server_set_dir
func lyrascale_server_set_dir(
	handle C.int64_t,
	value *C.char,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	return configureString(handle, value, errorOut, func(ts *tsnet.Server, v string) {
		ts.Dir = v
	})
}

//export lyrascale_server_set_hostname
func lyrascale_server_set_hostname(
	handle C.int64_t,
	value *C.char,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	return configureString(handle, value, errorOut, func(ts *tsnet.Server, v string) {
		ts.Hostname = v
	})
}

//export lyrascale_server_set_auth_key
func lyrascale_server_set_auth_key(
	handle C.int64_t,
	value *C.char,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	return configureString(handle, value, errorOut, func(ts *tsnet.Server, v string) {
		ts.AuthKey = v
	})
}

//export lyrascale_server_set_control_url
func lyrascale_server_set_control_url(
	handle C.int64_t,
	value *C.char,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	return configureString(handle, value, errorOut, func(ts *tsnet.Server, v string) {
		ts.ControlURL = v
	})
}

//export lyrascale_server_set_ephemeral
func lyrascale_server_set_ephemeral(
	handle C.int64_t,
	value C.int32_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	return configureServer(handle, errorOut, func(_ *server, ts *tsnet.Server) {
		ts.Ephemeral = value != 0
	})
}

//export lyrascale_server_set_upload_logs
func lyrascale_server_set_upload_logs(
	handle C.int64_t,
	value C.int32_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	return configureServer(handle, errorOut, func(s *server, _ *tsnet.Server) {
		s.uploadLogs = value != 0
	})
}

//export lyrascale_server_set_log
func lyrascale_server_set_log(
	handle C.int64_t,
	enabled C.int32_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	return configureServer(handle, errorOut, func(s *server, _ *tsnet.Server) {
		s.setLog(enabled != 0)
	})
}

// lookupServerOp validates the common arguments of an asynchronous server
// operation and finds the server.
func lookupServerOp(handle C.int64_t, opOut *C.int64_t, errorOut **C.char) (*server, C.int32_t) {
	if opOut == nil {
		return nil, reject(errorOut, statusInvalidArgument, "lyrascale: op_out is NULL")
	}
	if !haveCallbacks() {
		return nil, reject(errorOut, statusInvalidArgument,
			"lyrascale: lyrascale_set_callbacks has not been called")
	}
	return lookupServer(handle, errorOut)
}

// beginServerOp is lookupServerOp that also starts the server.
func beginServerOp(handle C.int64_t, opOut *C.int64_t, errorOut **C.char) (*server, C.int32_t) {
	s, rejected := lookupServerOp(handle, opOut, errorOut)
	if s == nil {
		return nil, rejected
	}
	if err := s.ensureStarted(); err != nil {
		return nil, reject(errorOut, statusFailed, "%s", err)
	}
	return s, statusOk
}

//export lyrascale_server_up_async
func lyrascale_server_up_async(
	handle C.int64_t,
	state C.intptr_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	// Find and start the server here, so that Start never runs on the op's goroutine.
	s, rejected := beginServerOp(handle, opOut, errorOut)
	if s == nil {
		return rejected
	}
	// Wait on the op's goroutine until the node is up; closing the server cancels it.
	ctx, cancel := context.WithCancel(s.ctx)
	o := startOp(state, cancel)
	o.run(func() (int32, int64, string) {
		defer cancel()
		_, err := s.ts.Up(ctx)
		canceled := o.settle()
		if err != nil {
			st, msg := failure(err, canceled, s.isClosed())
			return st, 0, msg
		}
		return statusOk, 0, ""
	})
	*opOut = C.int64_t(o.id)
	return statusOk
}

//export lyrascale_server_ips
func lyrascale_server_ips(
	handle C.int64_t,
	ipsOut **C.char,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if ipsOut == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: ips_out is NULL")
	}
	s, rejected := lookupServer(handle, errorOut)
	if s == nil {
		return rejected
	}
	var ips []string
	if s.isStarted() {
		// Started: the backend exists, so TailscaleIPs can dereference it.
		ip4, ip6 := s.ts.TailscaleIPs()
		for _, ip := range []netip.Addr{ip4, ip6} {
			if ip.IsValid() {
				ips = append(ips, ip.String())
			}
		}
	}
	*ipsOut = C.CString(strings.Join(ips, ","))
	return statusOk
}

//export lyrascale_server_state_async
func lyrascale_server_state_async(
	handle C.int64_t,
	state C.intptr_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	// Asking for the state must not start the server: before Start it is nodeStateNoState.
	s, rejected := lookupServerOp(handle, opOut, errorOut)
	if s == nil {
		return rejected
	}
	// Ask the local backend on the op's goroutine, for at most 10 seconds.
	ctx, cancel := context.WithTimeout(s.ctx, 10*time.Second)
	o := startOp(state, cancel)
	o.run(func() (int32, int64, string) {
		defer cancel()
		value, err := backendState(ctx, s)
		canceled := o.settle()
		if err != nil {
			st, msg := failure(err, canceled, s.isClosed())
			return st, 0, msg
		}
		return statusOk, value, ""
	})
	*opOut = C.int64_t(o.id)
	return statusOk
}

func backendState(ctx context.Context, s *server) (int64, error) {
	if !s.isStarted() {
		return nodeStateNoState, nil
	}
	lc, err := s.ts.LocalClient()
	if err != nil {
		return 0, err
	}
	st, err := lc.StatusWithoutPeers(ctx)
	if err != nil {
		return 0, err
	}
	return nodeState(st.BackendState)
}

//export lyrascale_server_whois_async
func lyrascale_server_whois_async(
	handle C.int64_t,
	address *C.char,
	state C.intptr_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if address == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: address is NULL")
	}
	// Find and start the server here, so that Start never runs on the op's goroutine.
	s, rejected := beginServerOp(handle, opOut, errorOut)
	if s == nil {
		return rejected
	}
	// Copy the address now: the host frees it when this call returns.
	addressText := C.GoString(address)
	// Look the address up on the op's goroutine, for at most 10 seconds.
	ctx, cancel := context.WithTimeout(s.ctx, 10*time.Second)
	o := startOp(state, cancel)
	o.run(func() (int32, int64, string) {
		defer cancel()
		text, err := whoIsJSON(ctx, s, addressText)
		canceled := o.settle()
		if err != nil {
			st, msg := failure(err, canceled, s.isClosed())
			return st, 0, msg
		}
		return statusOk, 0, text
	})
	*opOut = C.int64_t(o.id)
	return statusOk
}

// whoIsJSON returns "" when no node in the netmap has the address.
func whoIsJSON(ctx context.Context, s *server, address string) (string, error) {
	// Ask the local backend which node has the address.
	lc, err := s.ts.LocalClient()
	if err != nil {
		return "", err
	}
	who, err := lc.WhoIs(ctx, address)
	if errors.Is(err, local.ErrPeerNotFound) {
		return "", nil
	}
	if err != nil {
		return "", err
	}
	// Keep only what TailscaleIdentity.FromJson in C# reads; the names are a contract with it.
	b, err := json.Marshal(struct {
		NodeName    string   `json:"nodeName"`
		Tags        []string `json:"tags"`
		LoginName   string   `json:"loginName"`
		DisplayName string   `json:"displayName"`
	}{who.Node.Name, who.Node.Tags, who.UserProfile.LoginName, who.UserProfile.DisplayName})
	if err != nil {
		return "", err
	}
	return string(b), nil
}

//export lyrascale_server_close
func lyrascale_server_close(handle C.int64_t, wait C.int32_t) (status C.int32_t) {
	defer guard(&status, nil)()
	s, ok := servers.remove(int64(handle))
	if !ok {
		return statusInvalidHandle
	}
	s.close(wait != 0)
	return statusOk
}
