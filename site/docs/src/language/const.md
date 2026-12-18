# `const`

`const` declares a constant, a named value worked out while compiling.

```celvi
~ mod example
~
~ use std.io.printLine
~
side: const i32 = 4
cells: const i32 = side * side

main: fun
{
	const rows = 3
	var grid: array[i32, rows * 2]
	printLine("{cells} {grid.length}")
}
```

```output
16 6
```

## Syntax

```forms
name: const Type = value
```

```forms
const name = value
const name: Type = value
```

## Declarations

At module level and in a type's body, a constant needs a type and a value. In a function, it needs a value, and its type can be inferred like a variable's, as [`val` and `var`](val.md) describes.

A module-level constant takes a [visibility](visibility.md) like other declarations.

## Constant values

The value must be a constant. Literals, other constants, enum cases, `null`, function names, and `sizeOf` are constants. So are operators on constants, arrays and records built from them, and calls to [constant functions](../constant-functions.md) and constant constructors. A `val` is not a constant, even when its value is a literal, and neither is `undef`.

Module-level constants can use each other in any order, but not in a circle. Each constant in the circle is reported.

```celvi
~ mod example
~
~ use std.io.printLine
~
Point: rec { x: i32, y: i32 }

square: const fun(x: i32) -> i32 => x * x

area: const i32 = square(side)
side: const i32 = 4
corner: const Point = Point(side, area)

main: fun
{
	printLine("{area} {corner.x} {corner.y}")
}
```

```output
16 4 16
```

A constant can be used where a value must be known while compiling, such as the length of an array type. A `val` cannot.

Constant expressions are computed while compiling, so overflow and division by zero in them are compile errors.

## Constants are values

A constant is a value, not a place in memory, so each use is the value itself. `@` on a constant gives the address of a read-only copy that lasts until the end of the block. A copy of more than 256 bytes gets a warning from the `LargeConstantCopy` lint. A module-level `val` is stored once instead.

A constant cannot be assigned, and its type cannot have a destructor.

## Pointers in constants

In a value worked out while compiling, such as a constant, an attribute or the initial value of a module-level variable, `@` on a literal or a constant points at data stored once in the program, for the whole run. So a constant can hold a pointer. Reading through such a pointer, moving it along an array and comparing it are constants too:

```celvi
~ mod example
~
~ use std.io.printLine
~
Names: rec
{
	data: imm[str]
	length: usize
}

options: const array[str, 3] = ["low", "medium", "high"]
names: const Names = Names(@options[0], 3)
last: const str = names.data[names.length - 1]

main: fun
{
	printLine("{names.data[1]} {last}")
}
```

```output
medium high
```

The pointer is read-only. A pointer to anything else, such as a `var`, a module `val` or a local of a constant function, isn't a constant.

## Constants in types

A constant in a type's body belongs to the type. It is named through the type, as `Board.width`, or by its bare name inside the type, and never through a value.

```celvi
~ mod example
~
~ use std.io.printLine
~
Board: rec
{
	width: const usize = 8

	squares: array[u8, width * width]
}

main: fun
{
	printLine("{Board.width} {sizeOf(Board)}")
}
```

```output
8 64
```

## Other uses of `const`

`const` also marks other things that are known while compiling.

| Form | Marks | Page |
| --- | --- | --- |
| `const fun`, `const op` | constant functions and operators | [Constant functions](../constant-functions.md) |
| `const get`, `const set`, `const prop` | constant accessors | [`prop`, `get` and `set`](prop.md) |
| `const length: usize` | value parameters | [Value parameters](value-parameters.md) |
| `impl const Trait`, `T: const Trait` | constant implementations and bounds | [`impl`](impl.md), [Constraints](constraints.md) |
| `bits: const u32` | constants that a trait requires | [`trait`](trait.md) |

## Diagnostics

| Message | Cause |
| --- | --- |
| Expected a type | A constant at module level or in a type has no type. |
| Expected '=' and an initial value | A constant at module level or in a type has no value. |
| Cannot declare constants without values | A constant in a function has no value. |
| The initial value of 'total' must be a constant | A constant's value is not a constant. |
| 'rows' is not a constant | A value that is not a constant is used where a value must be known while compiling. |
| Addition overflows 'i8' | A constant expression overflows. |
| Division by zero | A constant expression divides by zero. |
| Cannot store values with destructors in constants | A constant's type has a destructor. |
| Cannot reassign values | A constant is assigned. |
| 'first' depends on its own value | Module-level constants use each other in a circle. |
| Copies 320 bytes | A use of a constant copies more than 256 bytes. This is a warning. |
| Cannot use static fields through values | A type's constant is named through a value. |

## See also

- [Constants](../variables.md#constants) in the guide
- [Module-level variables and constants](../variables.md#module-level-variables-and-constants)
- [Static fields and constants](../methods.md#static-fields-and-constants)
- [Constant functions](../constant-functions.md)
- [`val` and `var`](val.md), [`undef`](undef.md)
