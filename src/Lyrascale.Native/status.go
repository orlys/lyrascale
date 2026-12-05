// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

/*
#include <stdint.h>
*/
import "C"

import "fmt"

// Status codes cross the native boundary. Values match TailscaleErrorCode in
// C# and may only be appended.
const (
	statusOk              = 0
	statusFailed          = 1
	statusInvalidHandle   = 2
	statusInvalidArgument = 3
	statusClosed          = 4
	statusCanceled        = 5
	statusInternalError   = 6
)

// setError stores message in *errorOut; the caller releases it with lyrascale_free.
func setError(errorOut **C.char, message string) {
	if errorOut != nil {
		*errorOut = C.CString(message)
	}
}

// reject reports a failure through errorOut and returns status.
func reject(errorOut **C.char, status int32, format string, args ...any) C.int32_t {
	setError(errorOut, fmt.Sprintf(format, args...))
	return C.int32_t(status)
}

// guard begins every exported function except lyrascale_free, which only calls
// C.free. The function it returns ends it: it turns a panic into
// statusInternalError so it never unwinds into the host.
func guard(status *C.int32_t, errorOut **C.char) func() {
	enterGo()
	return func() {
		defer leaveGo()
		if r := recover(); r != nil {
			*status = statusInternalError
			setError(errorOut, fmt.Sprintf("lyrascale: internal error: %v", r))
		}
	}
}

// failure classifies an error returned by a blocking call. Cancellation wins
// over closing because a canceled write closes its conn on purpose.
func failure(err error, canceled, closed bool) (int32, string) {
	switch {
	case canceled:
		return statusCanceled, "lyrascale: operation canceled"
	case closed:
		return statusClosed, "lyrascale: closed"
	default:
		return statusFailed, err.Error()
	}
}
