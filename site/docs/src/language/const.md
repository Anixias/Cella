# `const`

`const` declares a constant, a named value worked out while compiling.

## Forms

```forms
name: const Type = value
```

```forms
const name = value
const name: Type = value
```

## Rules

- At module level and in a type's body, a constant needs a type and a value: "Expected a type", "Expected '=' and an initial value". In a function, it needs a value, "Cannot declare constants without values", and its type can be inferred like a variable's (see [`val` and `var`](val.md)).
- The value must be a constant: "The initial value of 'total' must be a constant". Literals, other constants, enum cases, `null`, function names and `sizeOf` are constants, and so are operators on constants, arrays and records built from them, and calls to [constant functions](../constant-functions.md) and constant constructors. A `val` isn't, even when its value is a literal, and neither is `undef`.
- A constant can be used where a value must be known while compiling, such as the length of an array type. A `val` can't: "'rows' is not a constant".
- Constant expressions are computed while compiling, so overflow and division by zero are errors there: "Addition overflows 'i8'", "Division by zero".
- A constant's type can't have a destructor: "Cannot store values with destructors in constants".
- A constant can't be assigned: "Cannot reassign values".
- Module-level constants can use each other in any order, but not in a circle; each constant in the circle is reported: "'first' depends on its own value".
- A constant is a value, not a place in memory, so each use is the value itself. `@` on one gives the address of a read-only copy that lasts until the end of the block. A copy of more than 256 bytes gets the warning "Copies 320 bytes", from the `LargeConstantCopy` lint; a module-level `val` is stored once instead.
- A constant in a type's body belongs to the type. It's named through the type, as `Board.width`, or by its bare name inside the type, and never through a value: "Cannot use static fields through values".
- A module-level constant takes a [visibility](visibility.md) like other declarations.
- `const` also marks other things that are known while compiling:
  - constant functions and operators, `const fun` and `const op` ([Constant functions](../constant-functions.md));
  - constant accessors, `const get`, `const set` and `const prop` ([`prop`, `get` and `set`](prop.md));
  - value parameters, `const length: usize` ([Value parameters](value-parameters.md));
  - constant implementations and bounds, `impl const Trait` and `T: const Trait` ([`impl`](impl.md), [Constraints](constraints.md));
  - constants that a trait requires, `bits: const u32` ([`trait`](trait.md)).

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
square: const fun(x: i32) -> i32 => x * x

cells: const i32 = square(side)
side: const i32 = 4
greeting: const cstr = "hello"

Board: rec
{
	width: const usize = 8

	squares: array[u8, width * width]
}

main: fun
{
	const rows = 3
	val grid: array[i32, rows * 2]
	printf("%d %s %zu %zu\n", cells, greeting, grid.length, sizeOf(Board))
}
```

```output
16 hello 6 64
```

```celvi error
~ mod example
~
main: fun
{
	val rows = 3
	const cells = rows * 2
	val grid: array[i32, rows]
}
```

```errors
The initial value of 'cells' must be a constant
'rows' is not a constant
```

## See also

- [Constants](../variables.md#constants) in the guide
- [Module-level variables and constants](../variables.md#module-level-variables-and-constants)
- [Static fields and constants](../methods.md#static-fields-and-constants)
- [Constant functions](../constant-functions.md)
- [`val` and `var`](val.md), [`undef`](undef.md)
