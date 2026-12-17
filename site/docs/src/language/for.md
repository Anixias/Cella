# `for`

`for` runs a statement once for each number in a range, or for each element of an array or another collection.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	for i in 1..=3
		printLine("{i}")
}
```

```output
1
2
3
```

## Syntax

```forms
for name in start..end
	body

for name in start..=end
	body

for name in values
	body

for @name in values
	body

for name, count in source
	body
```

## Ranges

`start..end` counts up by one from `start` and stops before `end`. `start..=end` includes `end`. A range whose start is past its end gives no passes.

The bounds are integers or `char` values, never floats. They are evaluated once, before the first pass. The loop variable has the type `start + end` would have.

## Arrays and collections

Over an array, `name` is each element by value. That is a copy, or the element moved out when it cannot be copied, which uses up the array.

`@name` is a pointer to each element instead: a `ptr[T]` when the array can be changed, and an `imm[T]` when it cannot.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var scores = [90, 75, 60]
	for @score in scores
		*score += 5

	for score in scores
		printLine("{score}")
}
```

```output
95
80
65
```

A type defines its own `for` loops with an `in` [operator](op.md), and the same forms then work on its values.

## Counting passes

`for name, count in source` also counts the passes from 0, including the ones `cont` cuts short. The count's type comes from how it is used, and is `i32` when nothing settles it.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	for name, i in ["ant", "bee"]
		printLine("{i}: {name}")
}
```

```output
0: ant
1: bee
```

## Loop variables

The loop variable and the count are new on each pass, read-only, and exist only in the body. A loop variable named `_` is one the body does not use. The count cannot be `_`.

## Fields

A loop over `typeOf(Type).fields` runs once per field of the type, while compiling the program; [`typeOf`](typeof.md) covers it.

## Leaving early

`break` leaves the loop, and `cont` goes on with the next value. A label before `for` names the loop, as [`break` and `cont`](break.md) describes.

## See also

- [`for` over ranges](../control-flow.md#for-over-ranges) and [Counting passes](../control-flow.md#counting-passes) in the guide
- [Looping over arrays](../arrays.md#looping-over-arrays)
- [`break` and `cont`](break.md), [`typeOf`](typeof.md)
