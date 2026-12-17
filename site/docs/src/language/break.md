# `break` and `cont`

`break` leaves a loop, and `cont` ends the current pass and goes on with the next one.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	for i in 0..10
	{
		if i % 2 == 0
			cont

		if i > 7
			break

		printLine("{i}")
	}
}
```

```output
1
3
5
7
```

## Syntax

```forms
break
cont
break label
cont label

label: for name in source
	body
```

## Which loop

Without a label, both act on the innermost loop around them. With a label, they act on the loop it names, and leave every loop inside that one.

`cont` goes on with the next value in a `for` loop, and to the condition in `while` and `do`.

Outside a loop, both are errors.

## Labels

A label goes in front of any loop, whether `for`, `while`, `do`, or `loop`. Only loops take labels.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	search: for a in 1..10
	{
		for b in 1..10
		{
			if a * b == 12
			{
				printLine("{a} x {b}")
				break search
			}
		}
	}
}
```

```output
2 x 6
```

Labels have their own names, so a label can share a name with a variable. A loop inside another can reuse its label, and a jump with that name then means the inner loop.

## Cleanup

Leaving a block this way runs its [`defer`](defer.md) statements and destroys its variables, as reaching its end would.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	for i in 0..3
	{
		defer printLine("end {i}")
		if i == 1
			cont

		printLine("pass {i}")
	}
}
```

```output
pass 0
end 0
end 1
pass 2
end 2
```

## Jumps as values

Like `ret`, `break` and `cont` are expressions that never give a value, so they fit wherever a value is expected.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var total = 0
	for x in 1..=6
		total += match x % 2 { 0 => cont, else => x }

	printLine("{total}")
}
```

```output
9
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use 'break' outside loops | A `break` is outside a loop. |

## See also

- [`break` and `cont`](../control-flow.md#break-and-cont), [Labels](../control-flow.md#labels) and [Jumps as expressions](../control-flow.md#jumps-as-expressions) in the guide
- [`for`](for.md), [`while` and `do`](while.md), [`loop`](loop.md)
- [`defer`](defer.md)
