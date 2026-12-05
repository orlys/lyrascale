// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

/*
#include <stdlib.h>
#include "lyrascale.h"

static lyrascale_complete_fn complete_fn;
static lyrascale_log_fn log_fn;

static void lyrascale_store_callbacks(lyrascale_complete_fn complete, lyrascale_log_fn log) {
	complete_fn = complete;
	log_fn = log;
}

static void lyrascale_invoke_complete(intptr_t state, int32_t status, int64_t value,
                                      const char* text) {
	lyrascale_leave_go();
	complete_fn(state, status, value, text);
	lyrascale_enter_go();
}

static void lyrascale_invoke_log(int64_t server, const char* message) {
	lyrascale_leave_go();
	log_fn(server, message);
	lyrascale_enter_go();
}
*/
import "C"

import (
	"sync"
	"unsafe"
)

var callbacks struct {
	mu    sync.Mutex
	ready bool
}

// storeCallbacks accepts the callbacks once; later calls are rejected.
func storeCallbacks(complete C.lyrascale_complete_fn, log C.lyrascale_log_fn) bool {
	callbacks.mu.Lock()
	defer callbacks.mu.Unlock()
	if callbacks.ready || complete == nil || log == nil {
		return false
	}
	C.lyrascale_store_callbacks(complete, log)
	callbacks.ready = true
	return true
}

func haveCallbacks() bool {
	callbacks.mu.Lock()
	defer callbacks.mu.Unlock()
	return callbacks.ready
}

// invokeComplete passes text to the host for the duration of the call only.
func invokeComplete(state C.intptr_t, status int32, value int64, text string) {
	var ctext *C.char
	if text != "" {
		ctext = C.CString(text)
		defer C.free(unsafe.Pointer(ctext))
	}
	C.lyrascale_invoke_complete(state, C.int32_t(status), C.int64_t(value), ctext)
}

func invokeLog(server int64, message string) {
	if !haveCallbacks() {
		return
	}
	cmessage := C.CString(message)
	defer C.free(unsafe.Pointer(cmessage))
	C.lyrascale_invoke_log(C.int64_t(server), cmessage)
}
