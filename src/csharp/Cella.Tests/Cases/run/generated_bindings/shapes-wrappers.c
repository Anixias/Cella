#include <shapes.h>

__typeof__(int) cella_SHP_Twice(__typeof__(int) value)
{
	return (SHP_Twice)(value);
}

__typeof__(_Bool) cella_SHP_Contains(__typeof__(const SHP_Point *) min, __typeof__(const SHP_Point *) max, __typeof__(SHP_Point) point)
{
	return (SHP_Contains)(min, max, point);
}

__typeof__(void) cella_SHP_Reset(void)
{
	(SHP_Reset)();
}

uint32_t cella_SHP_PACK(int r, int g, int b)
{
	return SHP_PACK(r, g, b);
}
