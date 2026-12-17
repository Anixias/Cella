# `ext`

`ext` declares functions and globals that are defined in C. It also marks Celvi functions, globals, and types that C can use.

```celvi
~ mod example
~
ext
{
	printf: fun(format: cstr, ...) -> i32
	abs: fun(value: i32) -> i32
}

main: fun
{
	printf("%d\n", abs(-5))
}
```

```output
5
```

## Syntax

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

## Blocks

An `ext` block declares functions and globals defined outside the program's Celvi code. A module can have any number of blocks, and a block with one member can drop the braces. The names are ordinary module names.

A [visibility](visibility.md) word before the block applies to every member, and the members then cannot have one of their own. In a plain block, each member can have its own after its name, as in `puts: pvt fun(text: cstr) -> i32`, but not before it.

## Signatures

A signature is complete and has no body. Every parameter has a name and a type. A C function that returns `void` has no `->`, and one that never returns is `-> never`. `ext` functions cannot be overloaded.

A parameter list that ends in `...` takes extra arguments, as C's `printf` does. It needs a parameter before the `...`. Extra arguments follow C's promotions, and records, arrays, `str`, and plain enums cannot be passed as extra arguments.

`var` and `val` in a block declare C globals, without a value.

## C names

The C name is the declaration's own name, unless `ext("cName")` before `fun`, `val`, or `var` gives it. It must be a plain identifier.

Since the names are separate, one C function can be declared several times with different Celvi signatures, in one module or in several. Each call uses the signature of the declaration it names.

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
	writeLine: ext("puts") fun(text: cstr) -> i32
	clearInts: ext("memset") fun(target: ptr[array[i32, 4]], value: i32, count: usize) -> ptr
	clearBytes: ext("memset") fun(target: ptr, value: i32, count: usize) -> ptr
}

main: fun
{
	var values = [5, 3, 9, 1]
	clearInts(@values, 0, sizeOf(array[i32, 4]))
	var bytes = [7u8, 7, 7]
	clearBytes(@bytes, 0, 2)
	writeLine("cleared")
	printf("%d %d %d\n", values[0], bytes[1], bytes[2])
}
```

```output
cleared
0 0 7
```

## Libraries

`ext("library")` on a block links that library, from the project's folder or the linker's library paths. `ext("user32")` links `user32.lib` on Windows, and `ext("m")` links `libm.so` or `libm.a` on Linux. A block without a library uses the C runtime and the system libraries every program links.

## Types in signatures

What appears in an `ext` signature must have the same meaning in C. That allows numbers, `bool`, `char`, `cstr`, pointers, `ext enum` values, `ext fun` types, and records and unions made of them. Pointers can point to anything but trait objects and templates.

Everything else is an error, including `str`, types with destructors, plain enums, function types, arrays by value, and trait objects. A type parameter can appear only with the `ext` [constraint](constraints.md).

`ext enum` declares a C enum, which can hold any value of its tag type, as [`enum`](enum.md) describes.

## Function pointers

`ext fun[A, B -> R]` is the type of a C function pointer. Functions from `ext` blocks and `ext fun` definitions are values of it. Other functions named directly and lambdas without captures convert to it.

It converts to the matching [function type](function-types.md), but not the other way. Like a C function pointer, it can be `null` and compares with `==` and `!=`. Calling a null one crashes.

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
	qsort: fun(items: ptr, count: usize, size: usize, compare: ext fun[ptr, ptr -> i32])
}

descending: ext fun(left: ptr, right: ptr) -> i32 => *ptr[i32](right) - *ptr[i32](left)

main: fun
{
	var values = [5, 3, 9, 1]
	qsort(@values, 4, sizeOf(i32), descending)
	printf("%d %d %d %d\n", values[0], values[1], values[2], values[3])
}
```

```output
9 5 3 1
```

## Exporting to C

A top-level `ext fun` with a body is a Celvi function that uses the C calling convention. Made `pub`, it is exported under a plain C symbol, which is its own name or the one in `ext("cName")`. `pub ext val` and `pub ext var` with a value are exported the same way. Two `ext` definitions of one C name are an error. Types cannot have `ext` members.

`weak` before `ext` makes an `ext fun` with a body a [fallback](../calling-c.md#weak-definitions). When the program has another definition of the same C name, from any of its projects, that one is used instead, and calls to the weak function reach it too. A weak definition needs `ext` and a C name. A program has at most one weak definition of a name, as it has at most one other.

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
scale: pub ext("scale_value") fun(value: i32) -> i32 => value * 10
volume: pvt weak ext("app_volume") fun -> i32 => 5
loud: pvt ext("app_volume") fun -> i32 => 11

ext
{
	scaleThroughC: ext("scale_value") fun(value: i32) -> i32
}

main: fun
{
	printf("%d %d %d\n", scaleThroughC(4), volume(), loud())
}
```

```output
40 11 11
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot declare bodies for 'ext' functions | A function in an `ext` block has a body. |
| 'ext' functions cannot be overloaded | An `ext` function is overloaded. |
| Expected a parameter before '...' | `...` has no parameter before it. |
| Cannot pass 'Point' values to variadic functions | A record, array, `str`, or plain enum is passed as an extra argument. |
| Cannot use 'app.counter' as an 'ext' name | A C name is not a plain identifier. |
| Cannot use empty 'ext' names | A C name is empty. |
| Cannot initialize values in 'ext' blocks | A global in an `ext` block has a value. |
| Cannot find the library 'no_such_library' | A library named by `ext("library")` is missing. |
| Cannot use 'mod' in 'pvt' blocks | A member of a block with a visibility word has its own. |
| Cannot use 'pvt' in 'ext' blocks | A member of an `ext` block has a visibility word before its name. |
| 'shared' is defined by more than one 'ext' declaration | Two `ext` definitions, or two weak ones, have the same C name. |
| Cannot declare 'ext' functions in types | A type has an `ext` member. |
| Cannot use 'weak' without 'ext' | A weak definition is not `ext`. |
| Cannot use 'weak' without a C name | A weak definition has no `ext("cName")`. |
| 'shared' has weak definitions in both 'a' and 'b' | Two projects have weak definitions of the same C name. |
| Cannot convert a lambda with captures to 'ext fun[i32 -> i32]' | A lambda with captures is converted to an `ext fun` type. |
| Cannot use 'str' in 'ext' signatures | An `ext` signature has a `str`. |
| Cannot use types with destructors in 'ext' signatures | An `ext` signature has a type with a destructor. |
| Cannot use plain enums in 'ext' signatures | An `ext` signature has a plain enum. |
| Cannot use 'array[i32, 4]' in 'ext' signatures | An `ext` signature has a function type, an array by value, or a trait object. |
| Cannot use 'T' in 'ext' signatures | An `ext` signature has a type parameter without the `ext` constraint. |

## See also

- [Calling C](../calling-c.md) in the guide
- [`enum`](enum.md), [Constraints](constraints.md), [Function types](function-types.md), [Visibility](visibility.md)
- [Binding C libraries](../binding-c-libraries.md), [C variadics](../variadics.md#c-variadics)
