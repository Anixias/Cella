# `break` and `cont`

`break` leaves a loop, and `cont` ends the current pass and goes on with the next one.

## Forms

```forms
break
cont
break label
cont label

label: for name in source
	body
```

A label goes in front of any loop: `for`, `while`, `do` or `loop`.

## Rules

- Without a label, both act on the innermost loop around them. With a label, they act on the loop it names, and leave every loop inside that one.
- `cont` goes on with the next value in a `for` loop, and to the condition in `while` and `do`.
- Only loops take labels. Labels have their own names, so a label can share a name with a variable. A loop inside another can reuse its label, and a jump with that name then means the inner loop.
- Outside a loop, both are errors: "Cannot use 'break' outside loops".
- Leaving a block this way runs its `defer` statements and destroys its variables, as reaching its end would.
- Like `ret`, they are expressions that never give a value, so they fit wherever a value is expected: `match x % 2 { 0 => cont, else => x }`.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	search: for a in 1..10
	{
		for b in 1..10
		{
			if a * b == 12
			{
				printf("%d x %d\n", a, b)
				break search
			}
		}
	}

	for i in 0..10
	{
		if i % 2 == 0
			cont

		if i > 7
			break

		printf("%d\n", i)
	}
}
```

```output
2 x 6
1
3
5
7
```

## See also

- [`break` and `cont`](../control-flow.md#break-and-cont), [Labels](../control-flow.md#labels) and [Jumps as expressions](../control-flow.md#jumps-as-expressions) in the guide
- [`for`](for.md), [`while` and `do`](while.md), [`loop`](loop.md)
- [`defer`](defer.md)
