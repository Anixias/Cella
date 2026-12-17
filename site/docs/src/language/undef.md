# `undef`

`undef` as a local variable's initial value leaves the variable without a value on purpose, to be filled later.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var squares: array[i32, 4] = undef
	for i in 0..4
		squares[i] = i32(i * i)

	printLine("{squares[1]} {squares[3]}")
}
```

```output
1 9
```

## Syntax

```forms
var name: Type = undef
var name = undef[Type]
var name = undef
```

## Storage without a value

The variable gets storage but no value, and nothing is written to it, not even zeros. This saves clearing storage that is about to be filled anyway.

Giving the variable a value stores it without destroying anything, since nothing was there. When the scope ends, only what was given a value is destroyed.

## Where it is allowed

`undef` is only allowed as the initial value of a local `var`. It cannot be an argument, an assignment, an array element, or anything else.

A local `val` cannot start with `undef`. One declared with a type and no value is assigned later instead. A module variable, `val`, or `const` cannot start with `undef` either.

## The variable's type

`undef[Type]` names the type. A plain `undef` takes the variable's declared type, or without one, the type the variable's later uses give it.

When only literals are assigned to it, the first one decides as if it were the initial value, so `var n = undef` followed by `n = 5` makes an `i32`.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val wide: i64 = 7
	var total = undef
	total = wide

	var count = undef[u8]
	count = 200
	printLine("{total} {count}")
}
```

```output
7 200
```

## Filling before use

The compiler follows every path through the function, and reading the variable before it has a value is an error. So is a value given on only some paths.

A record can be filled one field at a time. The fields already set can be used, and the record counts as a whole value once every field is set.

```celvi
~ mod example
~
~ use std.io.printLine
~
Pair: rec
{
	left: i32
	right: i32
}

main: fun
{
	var pair: Pair = undef
	pair.left = 3
	pair.right = pair.left * 2
	printLine("{pair.left} {pair.right}")
}
```

```output
3 6
```

## Filling through a pointer

Taking the variable's address with `@` counts as filling it, so a function that writes through a pointer, or a loop through a pointer, can fill it. The address of an element covers the whole array, and the address of a field covers only that field.

```celvi
~ mod example
~
~ use std.io.printLine
~
ext
{
	memset: fun(target: ptr, value: i32, size: usize) -> ptr
}

main: fun
{
	var cleared = undef[array[i32, 4]]
	memset(@cleared, 0, sizeOf(array[i32, 4]))
	printLine("{cleared[2]}")
}
```

```output
0
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use 'undef' on local values | A local `val` starts with `undef`. |
| Cannot use 'undef' outside variable initializers | `undef` is used other than as a local variable's initial value. |
| Cannot use 'undef' on module variables | A module variable starts with `undef`. |
| Cannot use 'undef' on module values | A module `val` or `const` starts with `undef`. |
| Cannot infer the type of 'total' | A plain `undef` variable has no declared type, and its uses give none. |
| Cannot use uninitialized values | The variable is read before it has a value on every path. |
| Cannot use partly initialized values | A record is used whole before every field is set. |

## See also

- [undef](../variables.md#undef) in the guide
- [Filling `undef` storage](../raw-memory.md#filling-undef-storage) in the guide
- [`val` and `var`](val.md), [`own`](own.md)
