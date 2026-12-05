// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

// #include "lyrascale.h"
import "C"

// enterGo and leaveGo bracket Go code running on a thread of the host; see exception_darwin.c.
func enterGo() { C.lyrascale_enter_go() }

func leaveGo() { C.lyrascale_leave_go() }
