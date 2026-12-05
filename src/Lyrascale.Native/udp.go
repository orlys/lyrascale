// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import (
	"net"
	"sync/atomic"
)

var udpSockets table[*udpSocket]

type udpSocket struct {
	id     int64
	server *server
	pc     net.PacketConn
	// Set by lyrascale_udp_close or the server closing.
	closed atomic.Bool
}

func (u *udpSocket) close() {
	if u.closed.CompareAndSwap(false, true) {
		u.pc.Close()
	}
}

func (u *udpSocket) closeFromServer() {
	u.close()
}
