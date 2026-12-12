# cella bind

Generates Cella bindings from C headers. It ships in each version's folder as `cella-bind`, and the launcher runs it as `cella bind`.

## Known gaps

Structs bound without their fields or size:

- structs aligned to more than 16 bytes
- structs that store a `va_list`
- structs that store another library's struct, such as `struct tm`

Only use these through pointers that C hands out. A variable of such a type is too small for C to write to.

Skipped entirely:

- functions that pass or return one of those structs, or another library's struct, by value
- on Linux, functions that pass or return packed structs, or structs mixing bit fields with floats, by value (pointers to them work)
- functions using `long double` or `__int128`
- variadic functions defined in headers, and functions taking variadic callbacks
- struct-valued constants defined in headers, such as `static const Point origin = {0, 0};`

The tool names everything above when it runs.

Macros:

- Function-like macros need a C signature under `[Macros]`. The tool counts the ones without one, and `--list-macros` names them.
- Macros that aren't constants, such as attributes, code fragments and anything using `__LINE__` or `__FILE__`, are left out without a message.

Platforms:

- Only `windows-x64` and `linux-x64` are supported. Android needs Cella to support it first.
- For a platform other than the one it runs on, the tool reads the small stand-in system headers in `headers`. This works both ways: Linux bindings from Windows, and Windows bindings from Linux. If a library needs something the stand-ins lack, such as `windows.h`, the run stops with clang's error.
