# `while` and `do`

`while` repeats a statement as long as a condition is true. `do` checks the condition after each pass instead, so its body always runs at least once.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var n = 6
	var steps = 0
	while n != 1
	{
		if n % 2 == 0
			n /= 2
		else
			n = 3 * n + 1

		steps += 1
	}

	printLine("{steps} steps")
}
```

```output
8 steps
```

## Syntax

```forms
while condition
	body

do
	body
while condition
```

## Conditions

The condition is a `bool` expression, written without parentheses. `while` checks it before each pass, so its body may never run. `do` checks it after each pass.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var tries = 10
	do
	{
		printLine("try {tries}")
		tries += 1
	} while tries < 3
}
```

```output
try 10
```

Names bound by an [`is`](is.md) test in the condition of `while` exist in its body.

## Bodies

A body is one statement or a block, but not a declaration.

After a block, `do` usually has `while` on the closing brace's line, as in `} while n < 3`. After a single statement, `while` goes on its own line.

## Leaving early

`break` leaves the loop, and `cont` goes straight to the condition. A label before `while` or `do` lets a jump in an inner loop name this one, as [`break` and `cont`](break.md) describes.

## Endless loops

A `while true` that nothing leaves never ends, so a function needs no `ret` after it.

## See also

- [`while`](../control-flow.md#while) and [`do ... while`](../control-flow.md#do-while) in the guide
- [`loop`](loop.md), [`for`](for.md)
- [`break` and `cont`](break.md)
