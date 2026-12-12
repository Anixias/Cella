#pragma once
#include <stddef.h>
#include <stdint.h>
typedef unsigned (__stdcall *_beginthreadex_proc_type)(void *);
typedef void (__cdecl *_beginthread_proc_type)(void *);
uintptr_t __cdecl _beginthread(_beginthread_proc_type start, unsigned stackSize, void *argument);
uintptr_t __cdecl _beginthreadex(void *security, unsigned stackSize, _beginthreadex_proc_type start, void *argument, unsigned flags, unsigned *identifier);
void __cdecl _endthread(void);
void __cdecl _endthreadex(unsigned result);
