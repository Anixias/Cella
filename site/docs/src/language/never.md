# `never`

`never` is the result type of a function that never returns to its caller, because it ends the program or loops forever.

## Forms

```forms
name: fun(parameters) -> never
fun[Type -> never]
```

## Rules

- `never` is only a result type: of a function, an `ext` function or a function type. Anywhere else, such as a parameter, a variable, a field, a type argument or `sizeOf`, it's an error: "'never' can only be a return type". It has no values and no size.
- A `never` function can't `ret`, "Cannot return from 'stop'", and no path may reach the end of its body: "'falls' can reach its end". It ends by calling another `never` function, such as C's `exit`, by panicking, or by looping forever.
- A call to a `never` function ends its path, so a function needs no `ret` after one, and code after one gets the "Unreachable code" warning.
- A call to a `never` function, and `ret`, `break`, `cont` and `panic`, can stand where a value of any type is expected, such as a `match` arm.
- `main` can return `never`.
- `never` can't name anything else: "Cannot use 'never' as a name".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
ext
{
	exit: fun(code: i32) -> never
}

fail: fun(message: cstr) -> never
{
	printf("error: %s\n", message)
	exit(1)
}

divide: fun(a: i32, b: i32) -> i32
{
	if b != 0
		ret a / b

	fail("division by zero")
}

half: fun(n: i32) -> i32 => match n % 2
{
	0 => n / 2
	else => fail("odd number")
}

main: fun
{
	printf("%d %d\n", divide(10, 2), half(8))
	divide(1, 0)
}
```

```output
5 4
error: division by zero
```

## See also

- [Functions that never return](../functions.md#functions-that-never-return) in the guide
- [`fun`](fun.md), [`ret`](ret.md), [`panic`](panic.md)
- [Function types](function-types.md)
