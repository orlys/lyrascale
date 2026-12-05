// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

// Keeps the signal handling of .NET working once the Go runtime is loaded into the process.
//
// The Go runtime adds SA_ONSTACK to the handlers it finds, because a handler must not run on a
// goroutine stack, and puts its own handlers in front of those for SIGSEGV and SIGFPE. .NET is
// not written for either (dotnet/runtime#110368, golang/go#78883):
//
//   - The handlers for asynchronous signals (thread activation for a GC, SIGINT, SIGCHLD, ...)
//     must not run on the alternate stack. .NET handles a NullReferenceException on the
//     thread's own stack, using the SIGSEGV frame that stays at the top of the alternate stack;
//     a signal in between is placed there too and overwrites it. .NET gets its own handlers
//     back instead. They must not land on a goroutine stack either, so these signals are
//     blocked while a thread of .NET runs Go code, and on the threads of Go, which take the
//     mask of the thread that loads this library.
//   - SIGFPE (DivideByZeroException) and SIGTRAP (breakpoints) have to run on the normal stack.
//     They are synchronous and Go code does not raise them, so .NET gets its own handlers back.
//   - Go's handler for SIGSEGV blocks every signal. .NET leaves the handler without returning
//     from it (NullReferenceException), and the thread would keep them blocked. Faults outside
//     this library go to .NET directly.
//
// ponytail: Go unblocks SIGCHLD on its own threads, and on a thread of .NET the first time it
// runs Go code, so a SIGCHLD can still run on a goroutine stack. The kernel gives it to the
// main thread unless that one blocks it; keep the SA_ONSTACK of SIGCHLD if a crash is ever
// seen.

#define _GNU_SOURCE
#include <link.h>
#include <pthread.h>
#include <signal.h>
#include <stdint.h>
#include <ucontext.h>

#include "lyrascale.h"

// runtime/cgo's own, behind runtime.SetCgoTraceback; see save_host_actions.
struct cgo_traceback_functions {
    void *traceback;
    void (*context)(void *argument);
    void *symbolizer;
};
void x_cgo_set_traceback_functions(struct cgo_traceback_functions *functions);
void lyrascale_cgo_context(void *argument);

static struct sigaction host_actions[NSIG], go_fault;
static uintptr_t text_start, text_size;
static sigset_t asynchronous;

static uintptr_t interrupted_pc(const ucontext_t *context) {
#if defined(__x86_64__)
    return (uintptr_t)context->uc_mcontext.gregs[REG_RIP];
#elif defined(__aarch64__)
    return (uintptr_t)context->uc_mcontext.pc;
#else
#error unsupported architecture
#endif
}

static void on_fault(int signal, siginfo_t *info, void *state) {
    if (interrupted_pc(state) - text_start < text_size) {
        // Go's handler expects the mask it was installed with
        sigset_t all;
        sigfillset(&all);
        pthread_sigmask(SIG_SETMASK, &all, NULL);
        go_fault.sa_sigaction(signal, info, state);
        return;
    }
    host_actions[SIGSEGV].sa_sigaction(signal, info, state);
}

static int find_text(struct dl_phdr_info *info, size_t size, void *data) {
    for (int i = 0; i < info->dlpi_phnum; i++) {
        const ElfW(Phdr) *header = &info->dlpi_phdr[i];
        uintptr_t start = info->dlpi_addr + header->p_vaddr;
        if (header->p_type == PT_LOAD && (header->p_flags & PF_X) != 0 &&
            (uintptr_t)data - start < header->p_memsz) {
            text_start = start;
            text_size = header->p_memsz;
            return 1;
        }
    }
    return 0;
}

static int has_handler(const struct sigaction *action) {
    return (action->sa_flags & SA_SIGINFO) != 0 && action->sa_handler != SIG_DFL &&
           action->sa_handler != SIG_IGN;
}

// The priority makes this run before the constructor that starts the Go runtime.
__attribute__((constructor(101))) static void save_host_actions(void) {
    dl_iterate_phdr(find_text, (void *)on_fault);
    for (int signal = 1; signal < NSIG; signal++) {
        sigaction(signal, NULL, &host_actions[signal]);
    }
    // Synchronous signals, and the ones Go handles itself
    static const int excluded[] = {SIGSEGV, SIGBUS, SIGFPE, SIGILL, SIGTRAP,
                                   SIGSYS, SIGABRT, SIGPIPE, SIGURG, SIGPROF};
    sigfillset(&asynchronous);
    for (size_t i = 0; i < sizeof(excluded) / sizeof(excluded[0]); i++) {
        sigdelset(&asynchronous, excluded[i]);
    }
    // The first thread of the Go runtime takes this mask, and every later one the mask of that.
    lyrascale_enter_go();
    // runtime.SetCgoTraceback would only work after the init functions of Go, which run in the
    // background; a call into Go that starts before then would not be bracketed.
    struct cgo_traceback_functions functions = {NULL, lyrascale_cgo_context, NULL};
    x_cgo_set_traceback_functions(&functions);
}

// Without a priority this runs after the constructor that starts the Go runtime: the Go linker
// puts the Go code before the C objects.
__attribute__((constructor)) static void unblock_loading_thread(void) {
    lyrascale_leave_go();
}

// lyrascale_restore_host_signals runs after the Go runtime has installed its handlers.
void lyrascale_restore_host_signals(void) {
    for (int signal = 1; signal < NSIG; signal++) {
        struct sigaction *host = &host_actions[signal], current;
        sigaction(signal, NULL, &current);
        if (has_handler(host) && (current.sa_sigaction == host->sa_sigaction ||
                                  signal == SIGFPE || signal == SIGTRAP)) {
            // The host had a handler and Go only added SA_ONSTACK to it, or the signal is
            // SIGFPE or SIGTRAP, which go back in any case
            sigaction(signal, host, NULL);
        }
    }
    sigaction(SIGSEGV, NULL, &go_fault);
    if (has_handler(&host_actions[SIGSEGV]) && has_handler(&go_fault)) {
        struct sigaction action = host_actions[SIGSEGV];
        action.sa_sigaction = on_fault;
        action.sa_flags |= SA_ONSTACK;
        sigaction(SIGSEGV, &action, NULL);
    }
}

// A signal sent to the thread meanwhile waits until it is back in native code; one sent to the
// process goes to another thread. Leaving also unblocks the ones the thread had blocked itself,
// which .NET does not do.
void lyrascale_enter_go(void) {
    pthread_sigmask(SIG_BLOCK, &asynchronous, NULL);
}

void lyrascale_leave_go(void) {
    pthread_sigmask(SIG_UNBLOCK, &asynchronous, NULL);
}

// cgo calls this in C before each call from C into Go, with Context 0, and after it returns,
// with the value set here; see runtime.SetCgoTraceback.
void lyrascale_cgo_context(void *argument) {
    uintptr_t *context = argument;
    if (*context == 0) {
        lyrascale_enter_go();
        *context = 1;
    } else {
        lyrascale_leave_go();
    }
}
