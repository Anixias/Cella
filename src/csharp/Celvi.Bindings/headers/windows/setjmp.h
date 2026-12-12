#pragma once
typedef struct _SETJMP_FLOAT128
{
	_Alignas(16) unsigned long long Part[2];
} jmp_buf[16];
