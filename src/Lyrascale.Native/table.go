// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import "sync"

// table hands out int64 handles starting at 1. Handles are never reused, so a
// stale handle can only miss; it can never reach a different object.
type table[T any] struct {
	mu   sync.Mutex
	next int64
	m    map[int64]T
}

func (t *table[T]) add(v T) int64 {
	t.mu.Lock()
	defer t.mu.Unlock()
	if t.m == nil {
		t.m = map[int64]T{}
	}
	t.next++
	t.m[t.next] = v
	return t.next
}

func (t *table[T]) get(id int64) (T, bool) {
	t.mu.Lock()
	defer t.mu.Unlock()
	v, ok := t.m[id]
	return v, ok
}

func (t *table[T]) remove(id int64) (T, bool) {
	t.mu.Lock()
	defer t.mu.Unlock()
	v, ok := t.m[id]
	delete(t.m, id)
	return v, ok
}

func (t *table[T]) len() int {
	t.mu.Lock()
	defer t.mu.Unlock()
	return len(t.m)
}
