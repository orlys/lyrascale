// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

/*
#include <stdlib.h>
#include "lyrascale.h"
*/
import "C"

import (
	"net"
	"net/netip"
	"time"
)

//export lyrascale_udp_bind
func lyrascale_udp_bind(
	handle C.int64_t,
	address *C.char,
	udpOut *C.int64_t,
	localOut **C.char,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if address == nil || udpOut == nil || localOut == nil {
		return reject(errorOut, statusInvalidArgument,
			"lyrascale: address, udp_out or local_out is NULL")
	}
	// Find and start the server.
	s, rejected := lookupServer(handle, errorOut)
	if s == nil {
		return rejected
	}
	if err := s.ensureStarted(); err != nil {
		return reject(errorOut, statusFailed, "%s", err)
	}
	// Bind, and hand the socket to the server so that closing the server closes it.
	pc, err := s.ts.ListenPacket("udp", C.GoString(address))
	if err != nil {
		return reject(errorOut, statusFailed, "%s", err)
	}
	local := pc.LocalAddr().String()
	u := &udpSocket{server: s, pc: pc}
	if !s.adopt(u) {
		pc.Close()
		return reject(errorOut, statusClosed, "lyrascale: closed")
	}
	// Publish the handle and the address the socket is bound to.
	u.id = udpSockets.add(u)
	*udpOut = C.int64_t(u.id)
	*localOut = C.CString(local)
	return statusOk
}

// beginUDPOp validates the common arguments of an asynchronous UDP operation.
// A zero-length datagram is valid and may come with a NULL buffer.
func beginUDPOp(
	handle C.int64_t,
	buffer *C.uint8_t,
	length C.int32_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (*udpSocket, C.int32_t) {
	if length < 0 || (buffer == nil && length > 0) || opOut == nil {
		return nil, reject(errorOut, statusInvalidArgument,
			"lyrascale: invalid datagram buffer")
	}
	if !haveCallbacks() {
		return nil, reject(errorOut, statusInvalidArgument,
			"lyrascale: lyrascale_set_callbacks has not been called")
	}
	u, ok := udpSockets.get(int64(handle))
	if !ok {
		return nil, reject(errorOut, statusInvalidHandle,
			"lyrascale: unknown udp socket %d", int64(handle))
	}
	return u, statusOk
}

//export lyrascale_udp_send_async
func lyrascale_udp_send_async(
	handle C.int64_t,
	buffer *C.uint8_t,
	length C.int32_t,
	address *C.char,
	state C.intptr_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if address == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: address is NULL")
	}
	u, rejected := beginUDPOp(handle, buffer, length, opOut, errorOut)
	if u == nil {
		return rejected
	}
	remote, err := netip.ParseAddrPort(C.GoString(address))
	if err != nil {
		return reject(errorOut, statusInvalidArgument, "%s", err)
	}
	to := net.UDPAddrFromAddrPort(remote)
	data := bufferOf(buffer, length)
	// ponytail: a started send is not interrupted, because the write deadline is
	// shared by concurrent sends. It only waits while gVisor's send buffer is
	// full, and closing the socket ends it.
	o := startOp(state, func() {})
	o.run(func() (int32, int64, string) {
		_, err := u.pc.WriteTo(data, to)
		o.settle()
		if err != nil {
			st, msg := failure(err, false, u.closed.Load())
			return st, 0, msg
		}
		return statusOk, 0, ""
	})
	*opOut = C.int64_t(o.id)
	return statusOk
}

//export lyrascale_udp_receive_async
func lyrascale_udp_receive_async(
	handle C.int64_t,
	buffer *C.uint8_t,
	length C.int32_t,
	state C.intptr_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	u, rejected := beginUDPOp(handle, buffer, length, opOut, errorOut)
	if u == nil {
		return rejected
	}
	data := bufferOf(buffer, length)
	// A past deadline makes the pending ReadFrom return without consuming a datagram.
	o := startOp(state, func() { u.pc.SetReadDeadline(time.Now()) })
	o.run(func() (int32, int64, string) {
		n, from, err := u.pc.ReadFrom(data)
		canceled := o.settle()
		if canceled {
			u.pc.SetReadDeadline(time.Time{})
		}
		if err != nil {
			st, msg := failure(err, canceled, u.closed.Load())
			return st, 0, msg
		}
		return statusOk, int64(n), from.String()
	})
	*opOut = C.int64_t(o.id)
	return statusOk
}

//export lyrascale_udp_close
func lyrascale_udp_close(handle C.int64_t) (status C.int32_t) {
	defer guard(&status, nil)()
	u, ok := udpSockets.remove(int64(handle))
	if !ok {
		return statusInvalidHandle
	}
	u.close()
	u.server.release(u)
	return statusOk
}
