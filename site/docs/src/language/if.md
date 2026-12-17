# `if`

`if` runs a statement when a condition is true, and `else` runs another one when it's false.

## Forms

```forms
if condition
	body

if condition
	body
else
	body
```

## Rules

- The condition is a `bool` expression, written without parentheses. A number or a pointer isn't a condition on its own: "Cannot convert type 'i32' to 'bool'".
- A body is one statement or a block. It can't be a declaration, since the name would end with the body: "Cannot use declarations as whole bodies".
- `else if` is an `else` whose body is another `if`. There is no `elif`.
- An `else` belongs to the nearest `if` before it that has none.
- Names bound by an `is` test in the condition exist in the body and on the right of `&&`, but not in the `else`.
- `if` gives no value. For a value that depends on a condition, use a [`match`](match.md) expression: `match a > b { true => a, else => b }`.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
describe: fun(n: i32)
{
	if n < 0
		printf("%d is negative\n", n)
	else if n == 0
		printf("zero\n")
	else
	{
		printf("%d is positive\n", n)
		if n % 2 == 0
			printf("and even\n")
	}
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
and even
```

## See also

- [`if` and `else`](../control-flow.md#if-and-else) in the guide
- [`is` and patterns](is.md)
- [`match`](match.md)
