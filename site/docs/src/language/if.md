# `if`

`if` runs a statement when a condition is true, and `else` runs another one when it is false.

```celvi
~ mod example
~
~ use std.io.printLine
~
describe: fun(n: i32)
{
	if n < 0
		printLine("{n} is negative")
	else if n == 0
		printLine("zero")
	else
		printLine("{n} is positive")
}

main: fun
{
	describe(-4)
	describe(0)
	describe(6)
}
```

```output
-4 is negative
zero
6 is positive
```

## Syntax

```forms
if condition
	body

if condition
	body
else
	body
```

## Conditions

The condition is a `bool` expression, written without parentheses. A number or a pointer is not a condition on its own.

## Bodies

A body is one statement or a block. It cannot be a declaration, since the name would end with the body.

## `else`

`else if` is an `else` whose body is another `if`. There is no `elif`.

An `else` belongs to the nearest `if` before it that has none.

```celvi
~ mod example
~
~ use std.io.printLine
~
check: fun(n: i32)
{
	if n > 0
		if n % 2 == 0
			printLine("{n} is even")
		else
			printLine("{n} is odd")
}

main: fun
{
	check(3)
	check(4)
	check(-1)
}
```

```output
3 is odd
4 is even
```

## Bindings from `is`

Names bound by an [`is`](is.md) test in the condition exist in the body and on the right of `&&`, but not in the `else`.

```celvi
~ mod example
~
~ use std.io.printLine
~
Shape: enum
{
	circle(radius: f64)
	square(side: f64)
}

main: fun
{
	val shape = Shape.circle(2.5)
	if shape is circle(val r) && r > 1
		printLine("circle of radius {r}")
}
```

```output
circle of radius 2.5
```

## Values

`if` gives no value. A value that depends on a condition comes from a [`match`](match.md) expression, such as `match a > b { true => a, else => b }`.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot convert type 'i32' to 'bool' | A number is used as a condition. |
| Cannot use declarations as whole bodies | A body is a declaration. |

## See also

- [`if` and `else`](../control-flow.md#if-and-else) in the guide
- [`is` and patterns](is.md)
- [`match`](match.md)
