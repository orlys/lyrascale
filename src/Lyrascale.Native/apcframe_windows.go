// Copyright (c) 2026 orlys
// SPDX-License-Identifier: BSD-3-Clause

//go:build amd64 && testcontrol

package main

/*
#include <windows.h>

typedef BOOL(WINAPI *lyrascale_queue_apc2)(PAPCFUNC, HANDLE, ULONG_PTR, DWORD);

// QueueUserAPC2's APC_CALLBACK_DATA
typedef struct {
	ULONG_PTR Parameter;
	PCONTEXT ContextRecord;
	ULONG_PTR Reserved0;
	ULONG_PTR Reserved1;
} lyrascale_apc_data;

static volatile LONG lyrascale_apc_done;
static volatile LONG64 lyrascale_apc_bytes;

static void NTAPI lyrascale_apc(ULONG_PTR parameter) {
	char marker;
	lyrascale_apc_bytes = (LONG64)(((lyrascale_apc_data *)parameter)->ContextRecord->Rsp - (DWORD64)(ULONG_PTR)&marker);
	lyrascale_apc_done = 1;
}

static DWORD WINAPI lyrascale_apc_spin(LPVOID unused) {
	while (!lyrascale_apc_done) {
	}
	return 0;
}

// The stack bytes between the interrupted stack pointer and the APC routine's frame, or -1 when this Windows has no
// special user-mode APC with context
static long long lyrascale_apc_frame(void) {
	lyrascale_queue_apc2 queue = (lyrascale_queue_apc2)GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "QueueUserAPC2");
	if (queue == NULL) {
		return -1;
	}
	lyrascale_apc_done = 0;
	HANDLE thread = CreateThread(NULL, 0, lyrascale_apc_spin, NULL, 0, NULL);
	if (thread == NULL) {
		return -1;
	}
	// QUEUE_USER_APC_FLAGS_SPECIAL_USER_APC | QUEUE_USER_APC_CALLBACK_DATA_CONTEXT, what .NET suspends threads with
	long long bytes = -1;
	if (queue(lyrascale_apc, thread, 0, 0x1 | 0x10000)) {
		WaitForSingleObject(thread, INFINITE);
		bytes = lyrascale_apc_bytes;
	} else {
		lyrascale_apc_done = 1;
		WaitForSingleObject(thread, INFINITE);
	}
	CloseHandle(thread);
	return bytes;
}
*/
import "C"

// apcFrameBytes returns how many bytes of the interrupted thread's stack Windows uses to deliver the special
// user-mode APC that .NET suspends threads with, or -1 when this Windows has none. It grows with the XSAVE area.
func apcFrameBytes() int {
	return int(C.lyrascale_apc_frame())
}
