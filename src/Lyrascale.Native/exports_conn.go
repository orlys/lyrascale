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
	"errors"
	"io"
	"net"
	"time"
	"unsafe"
)

//export lyrascale_dial_async
func lyrascale_dial_async(
	handle C.int64_t,
	network, address *C.char,
	state C.intptr_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if network == nil || address == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: network or address is NULL")
	}
	// Find and start the server here, so that Start never runs on the op's goroutine.
	s, rejected := beginServerOp(handle, opOut, errorOut)
	if s == nil {
		return rejected
	}
	// Copy the strings now: the host frees them when this call returns.
	networkName, addressText := C.GoString(network), C.GoString(address)
	// Dial on the op's goroutine; closing the server cancels it through s.ctx.
	ctx, cancel := context.WithCancel(s.ctx)
	o := startOp(state, cancel)
	o.run(func() (int32, int64, string) {
		defer cancel()
		nc, err := s.ts.Dial(ctx, networkName, addressText)
		canceled := o.settle()
		if err != nil {
			st, msg := failure(err, canceled, s.isClosed())
			return st, 0, msg
		}
		id, ok := newConn(s, nc)
		if !ok {
			return statusClosed, 0, "lyrascale: closed"
		}
		return statusOk, id, ""
	})
	*opOut = C.int64_t(o.id)
	return statusOk
}

//export lyrascale_listen
func lyrascale_listen(
	handle C.int64_t,
	network, address *C.char,
	listenerOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if network == nil || address == nil || listenerOut == nil {
		return reject(errorOut, statusInvalidArgument,
			"lyrascale: network, address or listener_out is NULL")
	}
	// Find and start the server.
	s, rejected := lookupServer(handle, errorOut)
	if s == nil {
		return rejected
	}
	if err := s.ensureStarted(); err != nil {
		return reject(errorOut, statusFailed, "%s", err)
	}
	// Listen, and hand the listener to the server so that closing the server closes it.
	ln, err := s.ts.Listen(C.GoString(network), C.GoString(address))
	if err != nil {
		return reject(errorOut, statusFailed, "%s", err)
	}
	l := newListener(s, ln)
	if !s.adopt(l) {
		ln.Close()
		return reject(errorOut, statusClosed, "lyrascale: closed")
	}
	// Publish the handle and start accepting ahead of the host.
	l.id = listeners.add(l)
	go l.loop()
	*listenerOut = C.int64_t(l.id)
	return statusOk
}

//export lyrascale_accept_async
func lyrascale_accept_async(
	handle C.int64_t,
	state C.intptr_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if opOut == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: op_out is NULL")
	}
	if !haveCallbacks() {
		return reject(errorOut, statusInvalidArgument,
			"lyrascale: lyrascale_set_callbacks has not been called")
	}
	l, ok := listeners.get(int64(handle))
	if !ok {
		return reject(errorOut, statusInvalidHandle,
			"lyrascale: unknown listener %d", int64(handle))
	}
	// Take the next conn that loop accepted, unless the op is canceled or the listener stops.
	ctx, cancel := context.WithCancel(context.Background())
	o := startOp(state, cancel)
	o.run(func() (int32, int64, string) {
		defer cancel()
		select {
		case nc := <-l.conns:
			o.settle()
			id, ok := newConn(l.server, nc)
			if !ok {
				return statusClosed, 0, "lyrascale: closed"
			}
			return statusOk, id, ""
		case <-ctx.Done():
			o.settle()
			return statusCanceled, 0, "lyrascale: operation canceled"
		case <-l.done:
			// Closed by the host or the server, or stopped on its own with l.err. Read closed
			// first: after a close, loop may still be writing l.err.
			o.settle()
			if l.closed.Load() || l.err == nil {
				return statusClosed, 0, "lyrascale: closed"
			}
			return statusFailed, 0, l.err.Error()
		}
	})
	*opOut = C.int64_t(o.id)
	return statusOk
}

//export lyrascale_listener_close
func lyrascale_listener_close(handle C.int64_t) (status C.int32_t) {
	defer guard(&status, nil)()
	l, ok := listeners.remove(int64(handle))
	if !ok {
		return statusInvalidHandle
	}
	l.close()
	l.server.release(l)
	return statusOk
}

func lookupConn(handle C.int64_t, errorOut **C.char) (*conn, C.int32_t) {
	c, ok := conns.get(int64(handle))
	if !ok {
		return nil, reject(errorOut, statusInvalidHandle,
			"lyrascale: unknown conn %d", int64(handle))
	}
	return c, statusOk
}

func bufferOf(buffer *C.uint8_t, length C.int32_t) []byte {
	return unsafe.Slice((*byte)(unsafe.Pointer(buffer)), int(length))
}

// readResult maps a Read result: data or a peer's EOF is success; anything
// else fails. A conn closed on our side reads EOF from gVisor too, so the
// closed flag is checked before EOF.
func readResult(c *conn, n int, err error, canceled bool) (int32, string) {
	if n > 0 {
		return statusOk, ""
	}
	if c.closed.Load() {
		return failure(net.ErrClosed, canceled, true)
	}
	if err == nil || errors.Is(err, io.EOF) {
		return statusOk, ""
	}
	return failure(err, canceled, false)
}

//export lyrascale_conn_read
func lyrascale_conn_read(
	handle C.int64_t,
	buffer *C.uint8_t,
	length C.int32_t,
	readOut *C.int32_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if buffer == nil || length <= 0 || readOut == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: invalid read buffer")
	}
	c, rejected := lookupConn(handle, errorOut)
	if c == nil {
		return rejected
	}
	n, err := c.nc.Read(bufferOf(buffer, length))
	st, msg := readResult(c, n, err, false)
	if st != statusOk {
		return reject(errorOut, st, "%s", msg)
	}
	*readOut = C.int32_t(n)
	return statusOk
}

//export lyrascale_conn_write
func lyrascale_conn_write(
	handle C.int64_t,
	buffer *C.uint8_t,
	length C.int32_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if buffer == nil || length <= 0 {
		return reject(errorOut, statusInvalidArgument, "lyrascale: invalid write buffer")
	}
	c, rejected := lookupConn(handle, errorOut)
	if c == nil {
		return rejected
	}
	if _, err := c.nc.Write(bufferOf(buffer, length)); err != nil {
		st, msg := failure(err, false, c.closed.Load())
		return reject(errorOut, st, "%s", msg)
	}
	return statusOk
}

//export lyrascale_conn_read_async
func lyrascale_conn_read_async(
	handle C.int64_t,
	buffer *C.uint8_t,
	length C.int32_t,
	state C.intptr_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if buffer == nil || length <= 0 || opOut == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: invalid read buffer")
	}
	if !haveCallbacks() {
		return reject(errorOut, statusInvalidArgument,
			"lyrascale: lyrascale_set_callbacks has not been called")
	}
	c, rejected := lookupConn(handle, errorOut)
	if c == nil {
		return rejected
	}
	data := bufferOf(buffer, length)
	// A past deadline makes the pending Read return without consuming data.
	o := startOp(state, func() { c.nc.SetReadDeadline(time.Now()) })
	o.run(func() (int32, int64, string) {
		n, err := c.nc.Read(data)
		canceled := o.settle()
		if canceled {
			c.nc.SetReadDeadline(time.Time{})
		}
		st, msg := readResult(c, n, err, canceled)
		if st != statusOk {
			return st, 0, msg
		}
		return statusOk, int64(n), ""
	})
	*opOut = C.int64_t(o.id)
	return statusOk
}

//export lyrascale_conn_write_async
func lyrascale_conn_write_async(
	handle C.int64_t,
	buffer *C.uint8_t,
	length C.int32_t,
	state C.intptr_t,
	opOut *C.int64_t,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if buffer == nil || length <= 0 || opOut == nil {
		return reject(errorOut, statusInvalidArgument, "lyrascale: invalid write buffer")
	}
	if !haveCallbacks() {
		return reject(errorOut, statusInvalidArgument,
			"lyrascale: lyrascale_set_callbacks has not been called")
	}
	c, rejected := lookupConn(handle, errorOut)
	if c == nil {
		return rejected
	}
	data := bufferOf(buffer, length)
	// A canceled write may have sent part of the data, so the conn is closed.
	o := startOp(state, c.close)
	o.run(func() (int32, int64, string) {
		_, err := c.nc.Write(data)
		canceled := o.settle()
		if err != nil {
			st, msg := failure(err, canceled, c.closed.Load())
			return st, 0, msg
		}
		return statusOk, int64(len(data)), ""
	})
	*opOut = C.int64_t(o.id)
	return statusOk
}

//export lyrascale_conn_addresses
func lyrascale_conn_addresses(
	handle C.int64_t,
	localOut, remoteOut **C.char,
	errorOut **C.char,
) (status C.int32_t) {
	defer guard(&status, errorOut)()
	if localOut == nil || remoteOut == nil {
		return reject(errorOut, statusInvalidArgument,
			"lyrascale: local_out or remote_out is NULL")
	}
	c, rejected := lookupConn(handle, errorOut)
	if c == nil {
		return rejected
	}
	*localOut = C.CString(c.nc.LocalAddr().String())
	*remoteOut = C.CString(c.nc.RemoteAddr().String())
	return statusOk
}

//export lyrascale_conn_close
func lyrascale_conn_close(handle C.int64_t) (status C.int32_t) {
	defer guard(&status, nil)()
	c, ok := conns.remove(int64(handle))
	if !ok {
		return statusInvalidHandle
	}
	c.close()
	c.server.release(c)
	return statusOk
}
