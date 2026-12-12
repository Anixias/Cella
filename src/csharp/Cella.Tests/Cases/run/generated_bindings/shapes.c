#include "shapes.h"

struct SHP_Canvas
{
	const char *title;
	SHP_Shape shapes[4];
	int count;
};

static SHP_Canvas only;
int SHP_counter = 5;
const double SHP_ratios[2] = {0.5, 0.25};

SHP_Canvas *SHP_CreateCanvas(const char *title, size_t capacity)
{
	only.title = title;
	only.count = 0;
	return capacity <= 4 ? &only : 0;
}

void SHP_DestroyCanvas(SHP_Canvas *canvas)
{
	canvas->title = 0;
}

const char *SHP_GetTitle(const SHP_Canvas *canvas)
{
	return canvas->title;
}

bool SHP_AddShape(SHP_Canvas *canvas, const SHP_Shape *shape)
{
	if (canvas->count == 4)
		return false;

	canvas->shapes[canvas->count++] = *shape;
	return true;
}

int SHP_Visit(const SHP_Canvas *canvas, SHP_Listener listener)
{
	return SHP_VisitWith(canvas, listener.visit, listener.data);
}

int SHP_VisitWith(const SHP_Canvas *canvas, SHP_Visitor visitor, void *data)
{
	int visited = 0;
	for (int i = 0; i < canvas->count; i++)
		visited += visitor == 0 || visitor(data, &canvas->shapes[i]);

	return visited;
}

SHP_Point SHP_GetCenter(SHP_Shape shape)
{
	SHP_Point center = {
		(shape.data.box.min.x + shape.data.box.max.x) / 2,
		(shape.data.box.min.y + shape.data.box.max.y) / 2
	};
	return center;
}

float SHP_SumPoints(const SHP_Point points[], int count)
{
	float sum = 0;
	for (int i = 0; i < count; i++)
		sum += points[i].x + points[i].y;

	return sum;
}

long SHP_NextOrder(long order, unsigned long step)
{
	return order + (long)step;
}

wchar_t SHP_NextLetter(wchar_t letter)
{
	return letter + 1;
}

int64_t SHP_Sum(int count, ...)
{
	va_list values;
	va_start(values, count);
	int64_t sum = SHP_SumList(count, values);
	va_end(values);
	return sum;
}

int64_t SHP_SumList(int count, va_list values)
{
	int64_t sum = 0;
	for (int i = 0; i < count; i++)
		sum += va_arg(values, int);

	return sum;
}

int SHP_Match(int in, int str, int other)
{
	return in * 100 + str * 10 + other;
}

void SHP_SetFlags(SHP_Flags *flags, int value)
{
	flags->second = value;
	flags->level = -200;
	flags->kind = SHP_SHAPE_MATCH_KIND;
	flags->visible = true;
	flags->wide = 0xABCDEF0123;
	flags->storage = 250;
	flags->origin = 0;
}

int SHP_GetFlags(const SHP_Flags *flags)
{
	return flags->second;
}

int SHP_ReadFlags(SHP_Flags flags)
{
	return flags.first == 6 && flags.second == 21 && flags.level == 77 && flags.kind == SHP_SHAPE_2D_BOX_KIND &&
		!flags.visible && flags.wide == 0x1234567890 && flags.storage == 3 && flags.origin == 0;
}

int SHP_ReadPacked(const SHP_Packed *packed)
{
	return packed->tag == 1 && packed->value == 0xDEADBEEF && packed->ratio == 1.5f && packed->corner.y == 8 &&
		packed->low == 33 && packed->high == 2500;
}

int SHP_ReadPackedValue(SHP_Packed packed)
{
	return packed.tag;
}

int SHP_ReadLines(SHP_Lines lines)
{
	return lines.lines[0];
}

void SHP_Log(SHP_Logger logger, void *data, int count, ...)
{
	va_list values;
	va_start(values, count);
	logger(data, count, values);
	va_end(values);
}

#ifdef _WIN32
int SHP_PlatformWindows(void)
{
	return 1;
}
#else
int SHP_PlatformUnix(void)
{
	return 1;
}
#endif

int SHP_ReadMixed(const SHP_Mixed *mixed)
{
	return mixed->before * 100 + mixed->flags.second;
}
