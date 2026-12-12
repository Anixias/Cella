#pragma once
#include <stddef.h>
typedef long long time_t;
typedef long clock_t;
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
};
struct timespec
{
	time_t tv_sec;
	long tv_nsec;
};
