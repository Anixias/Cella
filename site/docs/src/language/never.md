# `never`

`never` is the result type of a function that never returns to its caller, because it ends the program or loops forever.

```celvi
~ mod example
~
~ use std.io.printLine
~
ext
{
	exit: fun(code: i32) -> never
}

fail: fun(message: str) -> never
{
	printLine("error: {message}")
	exit(1)
}

main: fun
{
	printLine("start")
	fail("stopped")
}
```

```output
start
error: stopped
```

## Syntax

```forms
name: fun(parameters) -> never
fun[Type -> never]
```

## Where it appears

`never` is only a result type, of a function, an `ext` function, or a function type. Anywhere else, such as a parameter, a variable, a field, a type argument, or `sizeOf`, it is an error. It has no values and no size.

`main` can return `never`. `never` cannot name anything else.

## Ending the function

A `never` function cannot `ret`, and no path may reach the end of its body. It ends by calling another `never` function, such as C's `exit`, by panicking, or by looping forever.

## Calling a `never` function

A call to a `never` function ends its path, so a function needs no `ret` after one. Code after one gets a warning.

A call to a `never` function, and `ret`, `break`, `cont`, and `panic`, can stand where a value of any type is expected, such as a `match` arm.

```celvi
~ mod example
~
~ use std.io.printLine
~
~ ext
~ {
~ 	exit: fun(code: i32) -> never
~ }
~
~ fail: fun(message: str) -> never
~ {
~ 	printLine("error: {message}")
~ 	exit(1)
~ }
~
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
	printLine("{divide(10, 2)} {half(8)}")
	divide(1, 0)
}
```

```output
5 4
error: division by zero
```

## Diagnostics

| Message | Cause |
| --- | --- |
| 'never' can only be a return type | `never` is used other than as a result type. |
| Cannot return from 'stop' | A `never` function has a `ret`. |
| 'falls' can reach its end | A path reaches the end of a `never` function's body. |
| Unreachable code | Code follows a call to a `never` function. This is a warning. |
| Cannot use 'never' as a name | Something other than the type is named `never`. |

## See also

- [Functions that never return](../functions.md#functions-that-never-return) in the guide
- [`fun`](fun.md), [`ret`](ret.md), [`panic`](panic.md)
- [Function types](function-types.md)
