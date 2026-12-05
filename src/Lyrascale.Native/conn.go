// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import (
	"net"
	"sync/atomic"
)

var conns table[*conn]

type conn struct {
	id     int64
	server *server
	nc     net.Conn
	// Set by lyrascale_conn_close, a canceled write, or the server closing.
	closed atomic.Bool
}

// newConn registers nc under s. It closes nc and fails if s closed meanwhile.
func newConn(s *server, nc net.Conn) (int64, bool) {
	c := &conn{server: s, nc: nc}
	if !s.adopt(c) {
		nc.Close()
		return 0, false
	}
	c.id = conns.add(c)
	return c.id, true
}

func (c *conn) close() {
	if c.closed.CompareAndSwap(false, true) {
		c.nc.Close()
	}
}

func (c *conn) closeFromServer() {
	c.close()
}
