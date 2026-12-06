// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

package main

import _ "unsafe"

// minStackSystem is what internal/stackoverlay sets: a special user-mode APC needs up to 11.7 KB of a goroutine
// stack, and .NET's callback a little more.
const minStackSystem = 16384

// runtimeStackSystem is defined only by the overlay from internal/stackoverlay, so a Windows build without it fails
// to link instead of leaving goroutine stacks open to the APCs that .NET suspends threads with.
//
//go:linkname runtimeStackSystem runtime.lyrascaleStackSystem
func runtimeStackSystem() int

func init() {
	if runtimeStackSystem() < minStackSystem {
		panic("lyrascale_native was built with a Go runtime that reserves too little stack for Windows APCs")
	}
}
