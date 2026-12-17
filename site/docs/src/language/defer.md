# `defer`

`defer` puts a statement off until the block around it ends.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	printLine("start")
	defer printLine("finish")
	printLine("working")
}
```

```output
start
working
finish
```

## Syntax

```forms
defer statement

defer
{
	statements
}
```

## When it runs

The statement runs however the block ends, whether at its closing brace or through a `ret`, `break`, `cont`, or `?` that leaves it. A `defer` that was never reached, because the block ended before it, does not run.

```celvi
~ mod example
~
~ use std.io.printLine
~
step: fun(n: i32) -> i32
{
	printLine("start {n}")
	defer printLine("finish {n}")
	if n == 1
		ret 10

	defer printLine("cleanup {n}")
	printLine("working")
	ret 20
}

main: fun
{
	step(1)
	step(2)
}
```

```output
start 1
finish 1
start 2
working
cleanup 2
finish 2
```

## Order

Several `defer`s in one block run in reverse order, the last one first. They take turns with the [destructors](drop.md) of the block's variables in the same order, so a `defer` can use everything declared before it.

```celvi
~ mod example
~
~ use std.io.printLine
~
Resource: own rec
{
	name: str

	drop: op
	{
		printLine("drop {self.name}")
	}
}

main: fun
{
	val first = Resource("first")
	defer printLine("defer after first")
	val second = Resource("second")
	defer printLine("defer after second")
}
```

```output
defer after second
drop second
defer after first
drop first
```

## Values

The statement sees the values its variables have when the block ends, not when `defer` was reached.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var count = 1
	defer printLine("count is {count}")
	count = 5
}
```

```output
count is 5
```

## Limits

A `defer` cannot be the whole body of an `if` or a loop.

A `defer` cannot leave its block. A `break` or `cont` in it can only act on a loop inside it, and `ret` is not allowed.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use 'defer' as whole bodies | A `defer` is the whole body of an `if` or a loop. |

## See also

- [`defer`](../control-flow.md#defer) in the guide
- [Ownership and destructors](../ownership.md)
- [`break` and `cont`](break.md)
