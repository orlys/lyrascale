// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

/*
#include <stdlib.h>
#include "lyrascale.h"
*/
import "C"

import "unsafe"

//export lyrascale_set_callbacks
func lyrascale_set_callbacks(
	complete C.lyrascale_complete_fn,
	log C.lyrascale_log_fn,
) (status C.int32_t) {
	defer guard(&status, nil)()
	if !storeCallbacks(complete, log) {
		return statusInvalidArgument
	}
	return statusOk
}

//export lyrascale_free
func lyrascale_free(pointer unsafe.Pointer) {
	C.free(pointer)
}

//export lyrascale_cancel
func lyrascale_cancel(handle C.int64_t) (status C.int32_t) {
	defer guard(&status, nil)()
	o, ok := ops.get(int64(handle))
	if !ok {
		return statusInvalidHandle
	}
	o.requestCancel()
	return statusOk
}
