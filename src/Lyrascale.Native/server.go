// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import (
	"context"
	"errors"
	"fmt"
	"net"
	"os"
	"sync"

	"tailscale.com/envknob"
	"tailscale.com/tsnet"
	"tailscale.com/types/logger"
)

var servers table[*server]

// child is a listener, conn or UDP socket that its server closes when the server closes.
type child interface {
	closeFromServer()
}

type server struct {
	id int64
	ts *tsnet.Server
	// Canceled on close; parent of every server op.
	ctx    context.Context
	cancel context.CancelFunc

	// Serializes Start against Close, as tsnet requires.
	mu       sync.Mutex
	started  bool
	closed   bool
	children map[child]struct{}
	// Off by default; tsnet only offers the process-wide no-logs switch.
	uploadLogs bool
	// The state directory this server created for an ephemeral node; removed after Close.
	tempDir string
}

var errStarted = errors.New("lyrascale: settings must be changed before the server starts")

func newServer() *server {
	ctx, cancel := context.WithCancel(context.Background())
	s := &server{
		ts:       &tsnet.Server{UserLogf: logger.Discard},
		ctx:      ctx,
		cancel:   cancel,
		children: map[child]struct{}{},
	}
	s.id = servers.add(s)
	return s
}

// configure applies a setting; tsnet reads its fields only at Start.
func (s *server) configure(apply func(ts *tsnet.Server)) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.started || s.closed {
		return errStarted
	}
	apply(s.ts)
	return nil
}

// ensureStarted starts tsnet synchronously so Start never runs inside a
// goroutine that could race with Close.
func (s *server) ensureStarted() error {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.closed {
		return net.ErrClosed
	}
	if !s.uploadLogs {
		// The log transport checks this on every dial, so it also stops nodes that
		// are already running from uploading.
		envknob.SetNoLogsNoSupport()
	}
	if s.ts.Dir == "" {
		dir, err := s.defaultDir()
		if err != nil {
			return err
		}
		s.ts.Dir = dir
	}
	if err := s.ts.Start(); err != nil {
		return err
	}
	s.started = true
	return nil
}

func (s *server) isStarted() bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.started
}

func (s *server) isClosed() bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.closed
}

// adopt registers c so close reaches it; it fails once the server is closed.
func (s *server) adopt(c child) bool {
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.closed {
		return false
	}
	s.children[c] = struct{}{}
	return true
}

func (s *server) release(c child) {
	s.mu.Lock()
	defer s.mu.Unlock()
	delete(s.children, c)
}

// close cancels pending server ops, closes every child, then closes tsnet.
func (s *server) close(wait bool) {
	s.mu.Lock()
	if s.closed {
		s.mu.Unlock()
		return
	}
	s.closed = true
	started := s.started
	tempDir := s.tempDir
	children := s.children
	s.children = nil
	s.mu.Unlock()

	s.cancel()
	for c := range children {
		c.closeFromServer()
	}
	if !started {
		// tsnet.Server.Close must not be called before Start.
		s.removeTempDir(tempDir)
		return
	}
	if wait {
		s.closeTailscale(tempDir)
	} else {
		go s.closeDetached(tempDir)
	}
}

func (s *server) closeTailscale(tempDir string) {
	s.ts.Close()
	s.removeTempDir(tempDir)
}

// closeDetached closes tsnet on a goroutine with no caller left to report to,
// so a panic is dropped.
func (s *server) closeDetached(tempDir string) {
	defer func() { _ = recover() }()
	s.closeTailscale(tempDir)
}

// defaultDir creates a temporary state directory for an ephemeral node. The C# side sets the
// directory of every other node, so tsnet never falls back to one named after the executable,
// which is always dotnet under `dotnet app.dll`.
func (s *server) defaultDir() (string, error) {
	if !s.ts.Ephemeral {
		return "", errors.New("lyrascale: a state directory is required for a node that is not ephemeral")
	}
	// ponytail: a crashed process leaves this directory behind; nothing sweeps old ones.
	dir, err := os.MkdirTemp("", "lyrascale-")
	if err != nil {
		return "", err
	}
	s.tempDir = dir
	return dir, nil
}

// removeTempDir deletes the directory, which holds the node key, once tsnet has closed.
func (s *server) removeTempDir(dir string) {
	if dir == "" {
		return
	}
	if err := os.RemoveAll(dir); err != nil && s.ts.Logf != nil {
		s.ts.Logf("lyrascale: removing state directory %s: %v", dir, err)
	}
}

// setLog routes both tsnet loggers to the host, or discards them.
func (s *server) setLog(enabled bool) {
	if !enabled {
		s.ts.Logf = nil
		s.ts.UserLogf = logger.Discard
		return
	}
	logf := func(format string, args ...any) {
		invokeLog(s.id, fmt.Sprintf(format, args...))
	}
	s.ts.Logf = logf
	s.ts.UserLogf = logf
}
