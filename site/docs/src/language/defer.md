# `defer`

`defer` puts a statement off until the block around it ends.

## Forms

```forms
defer statement

defer
{
	statements
}
```

## Rules

- The statement runs however the block ends: at its closing brace, or through a `ret`, `break`, `cont` or `?` that leaves it.
- Several `defer`s in one block run in reverse order, the last one first. They take turns with the destructors of the block's variables in the same order, so a `defer` can use everything declared before it.
- The statement sees the values its variables have when the block ends, not when `defer` was reached.
- A `defer` that was never reached, because the block ended before it, doesn't run.
- It can't be the whole body of an `if` or a loop: "Cannot use 'defer' as whole bodies".
- It can't leave its block: a `break` or `cont` in it can only act on a loop inside it, and `ret` isn't allowed.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
step: fun(n: i32) -> i32
{
	printf("start %d\n", n)
	defer printf("finish %d\n", n)
	if n == 1
		ret 10

	defer printf("cleanup %d\n", n)
	printf("working\n")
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

## See also

- [`defer`](../control-flow.md#defer) in the guide
- [Ownership and destructors](../ownership.md)
- [`break` and `cont`](break.md)
