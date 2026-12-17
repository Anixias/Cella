# `array`

`array[T, length]` holds a fixed number of values of type `T`, one after another.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var primes = [2, 3, 5, 7]
	val copy = primes
	primes[0] = 1
	printLine("{primes[0]} {copy[0]} {primes.length}")
}
```

```output
1 2 4
```

## Syntax

```forms
array[Type, length]
[value, value, value]
array[Type, length](make)
```

## Length and layout

The length is part of the type, a constant `usize` that can be 0. It can be a literal, a named constant, or any constant expression, such as `sizeOf(u32)`. A variable is not a constant, and a constant of another type needs a conversion. `a.length` is the length, a constant `usize`.

An array's size is its length times the size of `T`, with no padding between elements. Its alignment is that of `T`. An array lives wherever its variable does, and never allocates.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val grid = [[1, 2, 3], [4, 5, 6]]
	val bytes: array[u8, sizeOf(u32)] = [1, 2, 3, 4]
	printLine("{grid[1][2]} {sizeOf(grid)} {bytes.length}")
}
```

```output
6 24 4
```

## Literals

A literal's elements decide its type, and must share one. With a declared type, the elements take its element type, and their number must match the length. `[]` needs a declared type. [Literals](literals.md) has the full syntax.

## Indexing

`a[i]` is the element at index `i`, from 0. The index is a `usize`, or an unsigned type that converts to one. A signed index needs a conversion. Changing an element needs a `var` array.

A constant index is checked at compile time. Any other index past the end stops the program, in every build, unless the `BoundsChecks` setting is off.

```celvi
~ mod example
~
~ use std.io.printLine
~
pick: fun(values: array[i32, 4], index: usize) -> i32 => values[index]

main: fun
{
	val primes = [2, 3, 5, 7]
	printLine("{pick(primes, 3)}")
	printLine("{pick(primes, 4)}")
}
```

```output
7
Panic at main.ce:5:58: index out of bounds
```

## Default values

When the element type has a default, the array's default has every element at it. `array[i32, 3]()` gives it, a `var` declared without a value starts with it, and the array meets `T: default`. Otherwise the elements start uninitialized, and each must be set before it is read.

`array[T, N](make)` calls `make` with each index from 0 up, as a `usize`, and stores what it returns. It works for every element type.

```celvi
~ mod example
~
~ use std.io.printLine
~
Tile: rec
{
	id: i32

	new: op(id: i32)
	{
		self.id = id
	}
}

makeTile: fun(index: usize) -> Tile => Tile(i32(index) * 10)

main: fun
{
	var bytes: array[u8, 4]
	bytes[3] += 1
	val tiles = array[Tile, 3](makeTile)
	printLine("{bytes[0]} {bytes[3]} {tiles[2].id}")
}
```

```output
0 1 20
```

## Copying and moving

An array copies, and meets `T: copy`, when its elements copy. A copy has elements of its own. Otherwise the array moves, and its elements are dropped last first. An element moves out only at a constant index.

## Pointers

`@a` is a pointer to the whole array. It converts to a pointer to the first element where one is expected.

An array cannot appear in an `ext` signature. A pointer to one can.

```celvi
~ mod example
~
~ use std.io.printLine
~
total: fun(values: imm[array[i32, 4]]) -> i32
{
	var sum = 0
	for value in *values
		sum += value

	ret sum
}

first: fun(values: imm[i32]) -> i32 => *values

main: fun
{
	val primes = [2, 3, 5, 7]
	printLine("{total(@primes)} {first(@primes)}")
}
```

```output
17 2
```

## Loops and operators

`for x in a` and `for @x in a` walk the elements, as [`for`](for.md) describes. Arrays have no operators of their own, `==` included.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'count' is not a constant | A variable is used as a length. |
| Cannot convert type 'i32' to 'usize' | A length is a constant of another type, or an index is signed. |
| The elements of this array have incompatible types: 'i32', 'str' | A literal's elements do not share a type. |
| Cannot convert type 'array[u8, 2]' to 'array[u8, 4]' | A literal's number of elements does not match the declared length. |
| Cannot infer the type of '[]' | `[]` has no declared type. |
| Cannot reassign values | An element of an array that is not a `var` is changed. |
| Index 4 is out of range for 'array[i32, 4]' | A constant index is past the end. |
| index out of bounds | An index is past the end at run time. This panic stops the program. |
| Cannot use uninitialized values | An element is read before it is set, in an array without a default. |
| Cannot move array elements at computed indices | An element moves out at an index that is not constant. |
| No operation defined for '==' between 'array[i32, 4]' and 'array[i32, 4]' | Two arrays are compared. |
| Cannot use 'array[i32, 2]' in 'ext' signatures | An `ext` signature has an array. |

## See also

- [Arrays](../arrays.md) in the guide
- [`for`](for.md), [`ptr` and `imm`](ptr.md), [`str` and `cstr`](str.md)
- [Literals](literals.md), [`own`](own.md), [Project settings](project-settings.md)
