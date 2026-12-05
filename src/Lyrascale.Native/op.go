// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

/*
#include <stdint.h>
*/
import "C"

import (
	"fmt"
	"sync"
)

var ops table[*op]

// op is one asynchronous call. Its worker goroutine completes it exactly once.
type op struct {
	id       int64
	state    C.intptr_t
	mu       sync.Mutex
	finished bool
	canceled bool
	onCancel func()
}

func startOp(state C.intptr_t, onCancel func()) *op {
	o := &op{state: state, onCancel: onCancel}
	o.id = ops.add(o)
	return o
}

// requestCancel runs onCancel at most once and only while the blocking call
// is still running, so a late cancel cannot disturb the next operation.
func (o *op) requestCancel() {
	o.mu.Lock()
	defer o.mu.Unlock()
	if o.finished || o.canceled {
		return
	}
	o.canceled = true
	o.onCancel()
}

// settle records that the blocking call returned and reports whether
// cancellation was requested.
func (o *op) settle() bool {
	o.mu.Lock()
	defer o.mu.Unlock()
	o.finished = true
	return o.canceled
}

// run executes work on a goroutine and completes the op with its result, or
// with statusInternalError if work panics.
func (o *op) run(work func() (int32, int64, string)) {
	go func() {
		status, value, text := int32(statusInternalError), int64(0), "lyrascale: internal error"
		defer func() {
			if r := recover(); r != nil {
				status, value, text = statusInternalError, 0,
					fmt.Sprintf("lyrascale: internal error: %v", r)
			}
			ops.remove(o.id)
			invokeComplete(o.state, status, value, text)
		}()
		status, value, text = work()
	}()
}
