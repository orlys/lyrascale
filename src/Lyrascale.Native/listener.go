// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import (
	"fmt"
	"net"
	"sync"
	"sync/atomic"
)

var listeners table[*listener]

type listener struct {
	id     int64
	server *server
	ln     net.Listener
	// Unbuffered: loop holds at most one accepted conn.
	conns     chan net.Conn
	done      chan struct{}
	closeOnce sync.Once
	// Set when the host or the server closed the listener.
	closed atomic.Bool
	// Why loop stopped on its own; read only after done is closed.
	err error
}

func newListener(s *server, ln net.Listener) *listener {
	return &listener{server: s, ln: ln, conns: make(chan net.Conn), done: make(chan struct{})}
}

// loop accepts ahead of lyrascale_accept_async, so a canceled accept never drops a
// connection: the conn waits here for the next accept.
func (l *listener) loop() {
	// A panic ends the loop like an Accept error, so pending accepts still complete.
	defer func() {
		if r := recover(); r != nil {
			l.err = fmt.Errorf("lyrascale: internal error: %v", r)
			l.shutdown()
		}
	}()
	for {
		nc, err := l.ln.Accept()
		if err != nil {
			// Closed or failed; lyrascale_accept_async tells the two apart once done is closed.
			l.err = err
			l.shutdown()
			return
		}
		select {
		case l.conns <- nc:
		case <-l.done:
			// The listener closed before an accept took nc.
			nc.Close()
			return
		}
	}
}

func (l *listener) shutdown() {
	l.closeOnce.Do(func() {
		close(l.done)
		l.ln.Close()
	})
}

func (l *listener) close() {
	l.closed.Store(true)
	l.shutdown()
}

func (l *listener) closeFromServer() {
	l.close()
}
