# Binding C libraries

`celvi bind` reads a C library's headers and writes the Celvi declarations for them: [`ext` blocks](calling-c.md), records, enums and constants. It suits libraries too large to declare by hand. The result is an ordinary source file that belongs in your repository, so only the person who generates it needs the headers, and building a project never runs the tool.

## Installing LLVM

Each Celvi version includes `celvi bind`, but the tool reads headers with `libclang` and compiles C code with `clang`, which come from LLVM. On Windows, install LLVM from its website or with `winget`:

```sh
winget install LLVM.LLVM
```

On Ubuntu and Debian:

```sh
sudo apt install clang llvm
```

The tool looks in the usual install folders. For an LLVM somewhere else, pass the library's path with `--libclang`, or set the `CELVI_LIBCLANG` environment variable to it.

## A first binding

This header, `include/gauge.h`, belongs to a small library that reads sensors:

```c
#pragma once
#include <stdint.h>

#define GAUGE_MAX_CHANNELS 16
#define GAUGE_VERSION "2.1"
#define GAUGE_CHANNEL_BIT(index) (1u << (index))

typedef struct gauge_device gauge_device;

typedef enum gauge_unit
{
    GAUGE_UNIT_CELSIUS,
    GAUGE_UNIT_PASCAL,
} gauge_unit;

typedef struct gauge_reading
{
    gauge_unit unit;
    float value;
    uint64_t time;
} gauge_reading;

typedef void (*gauge_callback)(const gauge_reading *reading, void *data);

gauge_device *gauge_open(const char *name);
void gauge_close(gauge_device *device);
_Bool gauge_read(gauge_device *device, int channel, gauge_reading *reading);
void gauge_watch(gauge_device *device, gauge_callback callback, void *data);

static inline float gauge_to_fahrenheit(float celsius)
{
    return celsius * 1.8f + 32.0f;
}
```

A settings file describes the binding. This one is `gauge.toml`:

```toml
Module = "gauge"
Library = "gauge"
Wrappers = "gauge-wrappers"
Headers = ["gauge.h"]
Prefixes = ["gauge_", "GAUGE_"]

[Macros]
GAUGE_CHANNEL_BIT = "unsigned int (int index)"
```

`--include` names the folder the headers are in, and can be repeated:

```sh
celvi bind gauge.toml --include include
```

```text
gauge -> gauge.ce (6 functions, 3 types, 2 constants)
```

The bindings go next to the settings file, under the same name:

```celvi group=gauge file=gauge.ce
mod gauge

Device: pub rec

Unit: pub ext enum
{
	celsius = 0
	pascal = 1
}

Reading: pub rec
{
	unit: Unit
	value: f32
	time: u64
}

pub ext("gauge")
{
	open: ext("gauge_open") fun(name: cstr) -> ptr[Device]
	close: ext("gauge_close") fun(device: ptr[Device])
	read: ext("gauge_read") fun(device: ptr[Device], channel: i32, reading: ptr[Reading]) -> bool
	watch: ext("gauge_watch") fun(device: ptr[Device], callback: ext fun[imm[Reading], ptr], data: ptr)
}

pub ext("gauge-wrappers")
{
	toFahrenheit: ext("celvi_gauge_to_fahrenheit") fun(celsius: f32) -> f32
	channelBit: ext("celvi_GAUGE_CHANNEL_BIT") fun(index: i32) -> u32
}

maxChannels: pub const i32 = 16
version: pub const cstr = "2.1"
```

The declarations are used like any module's:

```celvi group=gauge file=monitor.ce
mod monitor

use std.io.printLine

onReading: ext fun(reading: imm[gauge.Reading], data: ptr)
{
	printLine("{gauge.toFahrenheit(reading.value)}")
}

start: pub fun(name: cstr) -> ptr[gauge.Device]
{
	val device = gauge.open(name)
	if device != null
		gauge.watch(device, onReading, null)

	ret device
}
```

A binding can live in the project that uses it, or in a library project of its own that others [reference](projects.md):

```celp group=gauge
OutputType = "StaticLibrary"
```

The build still has to find the C library itself, as [Linking](calling-c.md#linking) describes. A DLL kept beside the import library in the bindings' folder is copied next to each program that uses them.

## What becomes what

| C | Celvi |
| --- | --- |
| function | member of an `ext` block |
| `struct`, `union` | `rec`, `union` |
| `struct` without a definition | `rec` without fields, used through pointers |
| `enum` | `ext enum` |
| macro with a constant value | `const` |
| `const T*`, `T*` | `imm[T]`, `ptr[T]` |
| `const char*` | `cstr` |
| `const void*`, `void*` | `imm`, `ptr` |
| function pointer | `ext fun[...]`, which can be `null` |
| bit fields, packed structs | `rec` with a property for each field |

Any pointer in C can be null, so check for it where the library's documentation says one can be. A `const char*` becomes a `cstr` even when the text isn't zero-terminated, so for a function that takes a pointer and a length, pass the length that goes with it.

### Names

Names lose the prefix listed in `Prefixes` and take Celvi's style: `gauge_open` becomes `open`, and `GAUGE_MAX_CHANNELS` becomes `maxChannels`. Enum cases also lose the words they all share. A name that is a Celvi keyword or built-in type gets `Value` added, so a function named `gauge_match` becomes `matchValue`.

Two C names that end up the same are an error, and `[Rename]` settles it:

```toml
[Rename]
gauge_Log = "writeLog"
```

## Header functions and macros

A library file only holds compiled functions. Functions defined in a header (`static inline`) and macros that take arguments aren't in it, so Celvi can't call them directly. With the `Wrappers` setting, the tool writes a small C file with a real function for each one and compiles it into a library that the bindings link: `gauge-wrappers.lib` for Windows and `libgauge-wrappers.a` for Linux. Keep both next to the bindings and check them in too.

Functions need nothing more. A macro's parameters have no types in C, so each macro you want needs a signature under `[Macros]`, written as a C function type without a name. The tool says how many macros it left out for lack of one, and `--list-macros` names them. Without the `[Macros]` table above, it prints:

```sh
celvi bind gauge.toml --include include --list-macros
```

```text
Macros without signatures: GAUGE_CHANNEL_BIT
```

Macros that are neither constants nor calls, such as attributes and code fragments, are left out.

## Platforms

The tool reads the headers once for `windows-x64` and once for `linux-x64`, whichever system it runs on. Declarations that are the same on both are written once, and the rest go in [`when` blocks](conditional-compilation.md#when-blocks). Set `Targets` for a library that exists on only one of them.

For the system it isn't running on, the tool uses small built-in versions of the C standard headers. A library that includes other system headers, such as `windows.h`, has to be bound on that system.

## Checking layouts

`--layout-test` also writes a project that compares the size and field offsets of every record with C's:

```sh
celvi bind gauge.toml --include include --layout-test layout
celvi run layout
```

```text
4 checks, 0 failed
```

## Settings

| Setting | Meaning |
| --- | --- |
| `Module` | The module's name. Required. |
| `Headers` | The headers to read, as in `#include <...>`. Required. Only declarations from these headers' folders are bound. |
| `Library` | The library the functions are in. Without it, they come from the C runtime and system libraries. |
| `Wrappers` | The name of the library to build for header functions and macros. |
| `Targets` | `"windows-x64"`, `"linux-x64"` or both, the default. |
| `Defines` | Macros to define before reading the headers, such as `"GAUGE_STATIC"` or `"GAUGE_LEVEL=2"`. |
| `Prefixes` | Prefixes to remove from names. |
| `Skip` | C names to leave out. |
| `[Rename]` | Celvi names for functions, types, enum cases and constants, by their C names. |
| `[Macros]` | C signatures for macros that take arguments. Needs `Wrappers`. |

## What can't be bound

The tool prints the name of everything it skips and why.

These structs are bound without their fields or size. Use them only through pointers that C hands out, since a variable of such a type is too small for C to write to:

- structs aligned to more than 16 bytes
- structs that store a `va_list`
- structs that store another library's struct, such as `struct tm`

These are skipped:

- functions that pass or return one of those structs by value
- on Linux, functions that pass or return packed structs, or structs mixing bit fields with floats, by value
- functions that use `long double` or `__int128`
- variadic functions defined in headers, and functions that take variadic callbacks
- struct constants defined in headers
