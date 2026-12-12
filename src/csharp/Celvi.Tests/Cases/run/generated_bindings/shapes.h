#ifndef SHAPES_H
#define SHAPES_H

#include <stdarg.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

#define SHP_VERSION_NAME "shapes \"1.2\" {beta}"
#define SHP_FLAG_FILLED ((uint64_t)0x8000000000000000)
#define SHP_LIMIT 12u
#define SHP_LOWEST (-2147483647 - 1)
#define SHP_SCALE 0.1f
#define SHP_TINY 1e-30
#define SHP_WHOLE 2.0
#define SHP_ENABLED ((bool)1)
#define SHP_MAX(a, b) ((a) > (b) ? (a) : (b))
#define SHP_INLINE static inline
#define SHP_PACK(r, g, b) (((uint32_t)(r) << 16) | ((uint32_t)(g) << 8) | (uint32_t)(b))
#define SHP_UNUSED(x) ((void)(x))
#define SHP_FILE __FILE__
#define SHP_LINE __LINE__
#define SHP_PLACE __FILE__ ": " SHP_VERSION_NAME
#define SHP_FUNCTION __func__

typedef struct SHP_Canvas SHP_Canvas;
typedef struct SHP_Opaque *SHP_OpaqueRef;
typedef uint32_t SHP_Id;

typedef enum SHP_ShapeKind
{
	SHP_SHAPE_CIRCLE_KIND = 1,
	SHP_SHAPE_2D_BOX_KIND,
	SHP_SHAPE_MATCH_KIND = 9
} SHP_ShapeKind;

typedef enum
{
	SHP_WIDE_NONE = 0,
	SHP_WIDE_ALL = 0xFFFFFFFFu
} SHP_Wide;

enum
{
	SHP_CORNERS = 4,
	SHP_BELOW = -3
};

typedef struct SHP_Point
{
	float x, y;
} SHP_Point;

typedef struct SHP_Shape
{
	SHP_ShapeKind kind;
	SHP_Id id;
	union
	{
		float radius;
		struct
		{
			SHP_Point min;
			SHP_Point max;
		} box;
	} data;
	char label[12];
	double weights[2][3];
	long order;
	wchar_t letter;
	bool in;
	struct SHP_Shape *next;
} SHP_Shape;

typedef struct SHP_Flags
{
	unsigned int first : 3;
	unsigned int second : 5;
	int : 4;
	int level : 9;
	SHP_ShapeKind kind : 5;
	bool visible : 1;
	uint64_t wide : 40;
	uint8_t storage;
	SHP_Point *origin;
} SHP_Flags;

#pragma pack(push, 1)
typedef struct SHP_Packed
{
	uint8_t tag;
	uint32_t value;
	float ratio;
	SHP_Point corner;
	unsigned int low : 6;
	unsigned int high : 12;
} SHP_Packed;
#pragma pack(pop)

typedef struct SHP_Mixed
{
	uint8_t before;
	SHP_Packed packed;
	SHP_Flags flags;
} SHP_Mixed;

typedef struct SHP_Lines
{
	_Alignas(64) int lines[4];
} SHP_Lines;

typedef struct SHP_Tail
{
	uint32_t count;
	uint16_t items[];
} SHP_Tail;

typedef bool (*SHP_Visitor)(void *data, const SHP_Shape *shape);

typedef void (*SHP_Logger)(void *data, int count, va_list values);

typedef struct SHP_Listener
{
	SHP_Visitor visit;
	void *data;
} SHP_Listener;

SHP_Canvas *SHP_CreateCanvas(const char *title, size_t capacity);
void SHP_DestroyCanvas(SHP_Canvas *canvas);
const char *SHP_GetTitle(const SHP_Canvas *canvas);
bool SHP_AddShape(SHP_Canvas *canvas, const SHP_Shape *shape);
int SHP_Visit(const SHP_Canvas *canvas, SHP_Listener listener);
int SHP_VisitWith(const SHP_Canvas *canvas, SHP_Visitor visitor, void *data);
SHP_Point SHP_GetCenter(SHP_Shape shape);
float SHP_SumPoints(const SHP_Point points[], int count);
long SHP_NextOrder(long order, unsigned long step);
wchar_t SHP_NextLetter(wchar_t letter);
int64_t SHP_Sum(int count, ...);
int SHP_Match(int in, int str, int);
void SHP_SetFlags(SHP_Flags *flags, int value);
int SHP_GetFlags(const SHP_Flags *flags);
int SHP_ReadFlags(SHP_Flags flags);
int SHP_ReadPacked(const SHP_Packed *packed);
int SHP_ReadMixed(const SHP_Mixed *mixed);
int64_t SHP_SumList(int count, va_list values);
int SHP_ReadPackedValue(SHP_Packed packed);
int SHP_ReadLines(SHP_Lines lines);
void SHP_Log(SHP_Logger logger, void *data, int count, ...);
extern int SHP_counter;
extern const double SHP_ratios[2];
static const int SHP_STEPS = 24;
static const SHP_Point SHP_ORIGIN = {0, 0};

SHP_INLINE int SHP_Twice(int value)
{
	return value * 2;
}

SHP_INLINE bool SHP_Contains(const SHP_Point *min, const SHP_Point *max, SHP_Point point)
{
	return point.x >= min->x && point.x <= max->x && point.y >= min->y && point.y <= max->y;
}

SHP_INLINE void SHP_Reset(void)
{
	SHP_counter = 0;
}

#ifdef _WIN32
int SHP_PlatformWindows(void);
#else
int SHP_PlatformUnix(void);
#endif

#endif
