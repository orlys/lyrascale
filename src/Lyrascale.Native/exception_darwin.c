// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

// .NET handles the hardware exceptions of its threads through Mach exception ports. When a
// thread faults, it is made to run .NET's handler on its current stack, below several KiB of
// saved state. If Go code faults (a nil dereference, which should become a panic), that is the
// small stack of a goroutine: the handler overflows it and corrupts the stacks of other
// goroutines.
//
// So a thread has no such ports while it runs Go code, and Go gets its faults as signals.

#include <mach/mach.h>
#include <pthread.h>

#include "lyrascale.h"

#define EXCEPTIONS (EXC_MASK_BAD_ACCESS | EXC_MASK_BAD_INSTRUCTION | EXC_MASK_ARITHMETIC)

// The ports .NET has set for this thread; empty while they are in place.
static _Thread_local struct {
    mach_msg_type_number_t count;
    exception_mask_t masks[EXC_TYPES_COUNT];
    mach_port_t ports[EXC_TYPES_COUNT];
    exception_behavior_t behaviors[EXC_TYPES_COUNT];
    thread_state_flavor_t flavors[EXC_TYPES_COUNT];
} host;

void lyrascale_enter_go(void) {
    host.count = EXC_TYPES_COUNT;
    if (thread_swap_exception_ports(pthread_mach_thread_np(pthread_self()), EXCEPTIONS,
                                    MACH_PORT_NULL, EXCEPTION_DEFAULT, THREAD_STATE_NONE,
                                    host.masks, &host.count, host.ports, host.behaviors,
                                    host.flavors) != KERN_SUCCESS) {
        host.count = 0;
    }
}

void lyrascale_leave_go(void) {
    for (mach_msg_type_number_t i = 0; i < host.count; i++) {
        if (host.ports[i] != MACH_PORT_NULL) {
            thread_set_exception_ports(pthread_mach_thread_np(pthread_self()), host.masks[i],
                                       host.ports[i], host.behaviors[i], host.flavors[i]);
            // The swap returned a reference of its own
            mach_port_deallocate(mach_task_self(), host.ports[i]);
        }
    }
    host.count = 0;
}
