# `array`

`array[T, length]` holds a fixed number of values of type `T`, one after another.

## Forms

```forms
array[Type, length]
[value, value, value]
array[Type, length](make)
```

## Rules

- The length is part of the type, a constant `usize` that can be 0. It can be a literal, a named constant or any constant expression, such as `sizeOf(u32)`. A variable isn't one, "'count' is not a constant", and a constant of another type needs a conversion: "Cannot convert type 'i32' to 'usize'".
- An array's size is its length times the size of `T`, with no padding between elements, and its alignment is that of `T`. It lives wherever its variable does, and never allocates.
- A literal's elements decide its type, and must share one: "The elements of this array have incompatible types: 'i32', 'str'". With a declared type, the elements take its element type, and their number must match the length: "Cannot convert type 'array[u8, 2]' to 'array[u8, 4]'". `[]` needs a declared type: "Cannot infer the type of '[]'". [Literals](literals.md) has the full syntax.
- `a[i]` is the element at index `i`, from 0. The index is a `usize`, or an unsigned type that converts to one; a signed index needs a conversion: "Cannot convert type 'i32' to 'usize'". Changing an element needs a `var` array: "Cannot reassign values".
- A constant index is checked at compile time: "Index 4 is out of range for 'array[i32, 4]'". Any other index past the end stops the program with "index out of bounds", in every build, unless the `BoundsChecks` setting is off.
- `a.length` is the length, a constant `usize`.
- When the element type has a default, the array's default has every element at it: `array[i32, 3]()` gives it, a `var` declared without a value starts with it, and the array meets `T: default`. Otherwise the elements start uninitialized, and each must be set before it's read: "Cannot use uninitialized values".
- `array[T, N](make)` calls `make` with each index from 0 up, as a `usize`, and stores what it returns. It works for every element type.
- An array can be copied, and meets `T: copy`, when its elements can, and a copy has elements of its own. Otherwise it moves, and its elements are dropped last first. An element moves out only at a constant index: "Cannot move array elements at computed indices".
- `@a` is a pointer to the whole array, and it converts to a pointer to the first element where one is expected.
- Arrays have no operators of their own, `==` included: "No operation defined for '==' between 'array[i32, 4]' and 'array[i32, 4]'". An array can't appear in an `ext` signature, "Cannot use 'array[i32, 2]' in 'ext' signatures"; a pointer to one can.
- `for x in a` and `for @x in a` walk the elements, as [`for`](for.md) describes.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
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

total: fun(values: imm[array[i32, 4]]) -> i32
{
	var sum = 0
	for value in *values
		sum += value

	ret sum
}

pick: fun(values: array[i32, 4], index: usize) -> i32 => values[index]

main: fun
{
	var primes = [2, 3, 5, 7]
	val copy = primes
	primes[0] = 1
	printf("%d %d %zu %d\n", copy[0], primes[0], primes.length, total(@primes))

	var bytes: array[u8, sizeOf(u32)]
	bytes[3] += 1
	val tiles = array[Tile, 3](makeTile)
	val grid = [[1, 2, 3], [4, 5, 6]]
	printf("%d %d %d %d %zu\n", bytes[0], bytes[3], tiles[2].id, grid[1][2], sizeOf(grid))
	printf("%d\n", pick(primes, 4))
}
```

```output
2 1 4 16
0 1 20 6 24
Panic at main.ce:29:58: index out of bounds
```

## See also

- [Arrays](../arrays.md) in the guide
- [`for`](for.md), [`ptr` and `imm`](ptr.md), [`str` and `cstr`](str.md)
- [Literals](literals.md), [`own`](own.md), [Project settings](project-settings.md)
