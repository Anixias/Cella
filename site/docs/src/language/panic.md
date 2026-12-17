# `panic`

`panic` stops the program with an optional message, through the `panic` operator that the file can see.

```celvi
~ mod example
~
~ use std.io.printLine
~
Shape: enum { triangle, square, circle }

corners: fun(shape: Shape) -> i32 => match shape
{
	triangle => 3
	square => 4
	circle => panic "a circle has no {nameOf(corners)}"
}

main: fun
{
	printLine("{corners(Shape.square)}")
	printLine("{corners(Shape.circle)}")
}
```

```output
4
Panic at main.ce:11:12: a circle has no corners
```

## Syntax

```forms
panic
panic message
module.panic message
```

A module's panic operators:

```forms
panic: op(message: Type, location: str) -> never
panic: op(location: str) -> never
```

## Messages

`panic` is a keyword, not a function. The message follows it like an operand, as in `panic "not a digit"`. The message is optional, and a `panic` at the end of a line has none.

`panic message` calls the visible operator that takes a message. It passes the message and the location where the `panic` is written, such as `main.ce:11:3`. A bare `panic` calls the location-only operator.

## Type

A `panic` expression's type is [`never`](never.md). The path that reaches it ends there, so it can end a function that returns a value or fill a `match` arm of any type. It cannot be stored.

## The standard library's operators

A project that uses the whole standard library sees its two operators in every file. Their message is a `str`, so a string with holes must be a constant one, and a run-time value in a hole is an error.

They write `Panic at`, the location, and the message to standard error, and end the program as a crash.

## Run-time checks

Failed run-time checks panic like a `panic` at the checked expression, with a fixed message such as `index out of bounds`, `addition overflow`, or `division by zero`. They pass the message to the operator that takes one, or call the location-only one when it is the only one visible.

When no operator is visible at all, a bare `panic` and failed checks crash the program without a message.

## Declaring panic operators

A panic operator is declared at the top level of a module, never in a type, and returns `never`.

It has one or two parameters, and the last one is a `str` location. A message parameter must accept a `str`, since checks pass theirs as `str`. A message type other than `str`, or a generic one, lets `panic` take other values.

A project without the standard library declares its own operators.

```celp group=own
OutputType = "Executable"
StandardLibrary = "None"
```

```celvi group=own
~ mod example
~
ext
{
	printf: fun(format: cstr, ...) -> i32
	exit: fun(code: i32) -> never
}

panic: op(message: str, location: str) -> never
{
	printf("stopped at %.*s: %.*s\n", i32(location.byteLength), location.data, i32(message.byteLength),
		message.data)
	exit(3)
}

main: fun
{
	val values = [1, 2, 3]
	for i in 0..4
		printf("%d\n", values[usize(i)])
}
```

```output group=own
1
2
3
stopped at main.ce:20:18: index out of bounds
```

## Which operator a file uses

`panic` is found like any other name. A file uses the operator its module declares or imports, and checks use the one visible in the file where the checked code is written. `module.panic` names one directly.

Two wildcard imports that both bring one in are an error, reported at each.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'never' can only be a return type | A `panic` expression is stored. |
| 'i32' is not a string | A message to the standard library's operators has a run-time value in a hole. |
| Cannot declare 'panic' operators in types | A panic operator is declared in a type. |
| 'panic' operators need one or two parameters | A panic operator has no parameters or more than two. |
| 'panic' operators need a 'str' location | A panic operator's last parameter is not a `str`. |
| 'panic' operators need a message that accepts 'str' | A panic operator's message type does not accept a `str`. |
| 'panic' operators must return 'never' | A panic operator does not return `never`. |
| 'panic' is ambiguous | Two wildcard imports both bring in a panic operator. |
| 'panic' doesn't accept a message | A `panic` has a message, and no visible operator takes one. |

## See also

- [Panicking on purpose](../panics.md#panicking-on-purpose) in the guide
- [The built-in checks](../panics.md#the-built-in-checks) and [Which panic a file uses](../panics.md#which-panic-a-file-uses) in the guide
- [`never`](never.md), [`op`](op.md), [Project settings](project-settings.md)
