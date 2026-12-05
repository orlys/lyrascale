// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

/*
void lyrascale_restore_host_signals(void);
*/
import "C"

// Calls from the host into Go are bracketed in signal_linux.c, callbacks into the host in
// callback.go.
func init() {
	C.lyrascale_restore_host_signals()
}
