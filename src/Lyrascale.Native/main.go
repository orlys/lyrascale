// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

// Package main builds lyrascale_native, a C ABI over tailscale.com/tsnet designed for P/Invoke.
//
// Handles are int64 values from Go-side tables and are never reused. Every
// exported function except lyrascale_free returns a status code; asynchronous
// functions that return statusOk complete exactly once through the callback
// registered with lyrascale_set_callbacks.
package main

func main() {}
