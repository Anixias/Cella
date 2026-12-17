# `loop`

`loop` repeats a statement until a jump leaves it.

## Forms

```forms
loop
	body
```

## Rules

- The body is one statement or a block, but not a declaration.
- `break` leaves the loop, and `ret` leaves the whole function. `cont` goes on with the next pass.
- A label before `loop` names it, so that a jump in an inner loop can leave it or go on with its next pass.
- A `loop` that no `break` leaves never ends, so the code after it can't be reached, and a function that ends with one needs no `ret` after it.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
firstPositive: fun(values: array[i32, 4]) -> i32
{
	var i: usize = 0
	loop
	{
		if values[i] > 0
			ret values[i]

		i += 1
	}
}

main: fun
{
	var tries = 0
	loop
	{
		tries += 1
		if tries == 3
			break
	}

	printf("%d %d\n", tries, firstPositive([0, -2, 5, 8]))
}
```

```output
3 5
```

`firstPositive` needs no `ret` after its loop, since only the `ret` inside it leaves.

## See also

- [`loop`](../control-flow.md#loop) in the guide
- [`while` and `do`](while.md), [`for`](for.md)
- [`break` and `cont`](break.md)
