#pragma once
typedef struct __jmp_buf_tag
{
	unsigned long storage[25];
} jmp_buf[1];
