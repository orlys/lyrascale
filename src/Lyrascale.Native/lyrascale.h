// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

#ifndef LYRASCALE_H
#define LYRASCALE_H

#include <stdint.h>

typedef void (*lyrascale_complete_fn)(intptr_t state, int32_t status, int64_t value,
                                      const char* text);
typedef void (*lyrascale_log_fn)(int64_t server, const char* message);

// Bracket Go code on a thread of the host, and the other way around its callbacks.
#if defined(__APPLE__) || defined(__linux__)
void lyrascale_enter_go(void);
void lyrascale_leave_go(void);
#else
static inline void lyrascale_enter_go(void) {}
static inline void lyrascale_leave_go(void) {}
#endif

#endif
