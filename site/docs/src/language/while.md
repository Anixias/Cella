# `while` and `do`

`while` repeats a statement as long as a condition is true, and `do` does the same but checks the condition after each pass, so its body always runs at least once.

## Forms

```forms
while condition
	body

do
	body
while condition
```

## Rules

- The condition is a `bool` expression, written without parentheses. `while` checks it before each pass, so its body may never run. `do` checks it after each pass.
- A body is one statement or a block, but not a declaration.
- After a block, `do` usually has `while` on the closing brace's line: `} while n < 3`. After a single statement, `while` goes on its own line.
- `break` leaves the loop, and `cont` goes straight to the condition. A label before `while` or `do` lets a jump in an inner loop name this one.
- A `while true` that nothing leaves never ends, so a function needs no `ret` after it.
- Names bound by an `is` test in the condition of `while` exist in its body.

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

	var tries = 10
	do
	{
		printf("try %d\n", tries)
		tries += 1
	} while tries < 3

	printf("%d steps\n", steps)
}
```

```output
try 10
8 steps
```

## See also

- [`while`](../control-flow.md#while) and [`do ... while`](../control-flow.md#do-while) in the guide
- [`loop`](loop.md), [`for`](for.md)
- [`break` and `cont`](break.md)
