//go:build testcontrol

// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

/*
#include <pthread.h>
#include <signal.h>
#include <stdint.h>

static int lyrascale_signal_blocked(int signal) {
	sigset_t current;
	pthread_sigmask(SIG_BLOCK, NULL, &current);
	return sigismember(&current, signal);
}
*/
import "C"

// lyrascale_test_signal_blocked reports whether the calling thread blocks signal while it runs
// Go code; see signal_linux.c.
//
//export lyrascale_test_signal_blocked
func lyrascale_test_signal_blocked(signal C.int32_t) (status C.int32_t) {
	defer guard(&status, nil)()
	return C.int32_t(C.lyrascale_signal_blocked(C.int(signal)))
}
