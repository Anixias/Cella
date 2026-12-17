# `ext`

`ext` declares functions and globals that are defined in C, and marks Celvi functions, globals and types that C can use.

## Forms

```forms
ext
{
	name: fun(parameter: Type, parameter: Type) -> Type
	name: fun(parameter: Type, ...) -> Type
	name: ext("cName") fun(parameter: Type) -> Type
	name: var Type
	name: ext("cName") val Type
}

ext name: fun(parameter: Type) -> Type

ext("library")
{
	declarations
}

pvt ext { ... }
```

```forms
name: ext fun(parameter: Type) -> Type => body
name: pub ext("cName") fun(parameter: Type) -> Type => body
name: pub ext("cName") var Type = value
name: weak ext("cName") fun(parameter: Type) -> Type => body
ext fun[Type, Type -> Type]
```

## Rules

- An `ext` block declares functions and globals defined outside the program's Celvi code. A module can have any number of blocks, and a block with one member can drop the braces. The names are ordinary module names.
- A signature is complete and has no body: "Cannot declare bodies for 'ext' functions". Every parameter has a name and a type, a C function that returns `void` has no `->`, and one that never returns is `-> never`.
- `ext` functions can't be overloaded: "'ext' functions cannot be overloaded".
- A parameter list that ends in `...` takes extra arguments, as C's `printf` does. It needs a parameter before it: "Expected a parameter before '...'". Extra arguments follow C's promotions, and records, arrays, `str` and plain enums can't be passed: "Cannot pass 'Point' values to variadic functions".
- The C name is the declaration's own name, unless `ext("cName")` before `fun`, `val` or `var` gives it. It must be a plain identifier: "Cannot use 'app.counter' as an 'ext' name", "Cannot use empty 'ext' names".
- Since the names are separate, one C function can be declared several times with different Celvi signatures, in one module or in several. Each call uses the signature of the declaration it names.
- `var` and `val` in a block declare C globals, without a value: "Cannot initialize values in 'ext' blocks".
- `ext("library")` on a block links that library, from the project's folder or the linker's library paths: `ext("user32")` links `user32.lib` on Windows, and `ext("m")` links `libm.so` or `libm.a` on Linux. A block without a library uses the C runtime and the system libraries every program links. A missing library: "Cannot find the library 'no_such_library'".
- A [visibility](visibility.md) word before the block applies to every member, which then can't have one of its own: "Cannot use 'mod' in 'pvt' blocks". In a plain block, each member can have its own, as in `puts: pvt fun(text: cstr) -> i32`, but not before its name: "Cannot use 'pvt' in 'ext' blocks".
- A top-level `ext fun` with a body is a Celvi function that uses the C calling convention. Made `pub`, it's exported under a plain C symbol, its own name or the one in `ext("cName")`, and so are `pub ext val` and `pub ext var` with a value. Two `ext` definitions of one C name: "'shared' is defined by more than one 'ext' declaration". Types can't have `ext` members: "Cannot declare 'ext' functions in types".
- `weak` before `ext` makes an `ext fun` with a body a [fallback](../calling-c.md#weak-definitions): when the program has another definition of the same C name, from any of its projects, that one is used instead, and calls to the weak function reach it too. A weak definition needs `ext` and a C name: "Cannot use 'weak' without 'ext'", "Cannot use 'weak' without a C name". A program has at most one weak definition of a name, as it has at most one other: "'shared' is defined by more than one 'ext' declaration", and across projects "'shared' has weak definitions in both 'a' and 'b'".
- `ext fun[A, B -> R]` is the type of a C function pointer. Functions from `ext` blocks and `ext fun` definitions are values of it, and other functions named directly and lambdas without captures convert to it: "Cannot convert a lambda with captures to 'ext fun[i32 -> i32]'". It converts to the matching [function type](function-types.md), but not the other way. Like a C function pointer, it can be `null` and compares with `==` and `!=`; calling a null one crashes.
- What appears in an `ext` signature must have the same meaning in C: numbers, `bool`, `char`, `cstr`, pointers, `ext enum` values, `ext fun` types, and records and unions made of them. Pointers can point to anything but trait objects and templates. Everything else is an error:
  - `str`: "Cannot use 'str' in 'ext' signatures";
  - a type with a destructor: "Cannot use types with destructors in 'ext' signatures";
  - a plain enum: "Cannot use plain enums in 'ext' signatures";
  - a function type, an array by value or a trait object: "Cannot use 'array[i32, 4]' in 'ext' signatures".
- A type parameter can appear in an `ext` signature only with the `ext` [constraint](constraints.md): "Cannot use 'T' in 'ext' signatures".
- `ext enum` declares a C enum, which can hold any value of its tag type; see [`enum`](enum.md).

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
ext
{
	printLine: ext("puts") fun(text: cstr) -> i32
	clearInts: ext("memset") fun(target: ptr[array[i32, 4]], value: i32, count: usize) -> ptr
	qsort: fun(items: ptr, count: usize, size: usize, compare: ext fun[ptr, ptr -> i32])
}

descending: ext fun(left: ptr, right: ptr) -> i32 => *ptr[i32](right) - *ptr[i32](left)

main: fun
{
	var values = [5, 3, 9, 1]
	qsort(@values, 4, sizeOf(i32), descending)
	printf("%d %d %d %d\n", values[0], values[1], values[2], values[3])

	clearInts(@values, 0, sizeOf(array[i32, 4]))
	printLine("cleared")
	printf("%d\n", values[0])
}
```

```output
9 5 3 1
cleared
0
```

## See also

- [Calling C](../calling-c.md) in the guide
- [`enum`](enum.md), [Constraints](constraints.md), [Function types](function-types.md), [Visibility](visibility.md)
- [Binding C libraries](../binding-c-libraries.md), [C variadics](../variadics.md#c-variadics)
