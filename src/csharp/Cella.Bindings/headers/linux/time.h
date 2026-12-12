#pragma once
#include <stddef.h>
#include <stdint.h>
typedef int64_t time_t;
typedef int64_t clock_t;
struct tm
{
	int tm_sec;
	int tm_min;
	int tm_hour;
	int tm_mday;
	int tm_mon;
	int tm_year;
	int tm_wday;
	int tm_yday;
	int tm_isdst;
	long tm_gmtoff;
	const char *tm_zone;
};
struct timespec
{
	time_t tv_sec;
	long tv_nsec;
};
