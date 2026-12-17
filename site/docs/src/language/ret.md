# `ret`

`ret` ends the function it is in and returns to the caller, with a value or without one.

```celvi
~ mod example
~
~ use std.io.printLine
~
describe: fun(n: i32) -> str
{
	if n < 0
		ret "negative"

	if n == 0
		ret "zero"

	ret "positive"
}

main: fun
{
	printLine("{describe(-5)} {describe(0)} {describe(8)}")
}
```

```output
negative zero positive
```

## Syntax

```forms
ret value
ret
name: fun(parameters) -> Type => expression
```

## Results

In a function with a result type, every path must end in `ret` with a value, or in something that never finishes, such as an endless `loop` or a call to a `never` function. A `ret` without a value there is an error.

The value converts to the result type as an assignment would. A function whose result type is `never` cannot return at all.

A function without a result type runs to its end or to a `ret` without a value. A value there is an error, and so is using a call to it as a value.

An expression body, `=> expression`, needs no `ret`. In a function with a result, the expression is the result. In one without, its value, if any, is thrown away.

## Leaving scopes

`ret` computes its value first. Then the `defer` statements and the destructors of the scopes it leaves run, from the innermost scope out, and the function returns. `ret` cannot leave a `defer`.

The value moves to the caller, and a returned local is not destroyed when the function ends. Returning a field moves only that field, so the rest of the value is destroyed as usual. `ret own name` is accepted, and the `own` is redundant.

```celvi
~ mod example
~
~ use std.io.printLine
~
File: own rec
{
	id: i32

	drop: op
	{
		printLine("close {self.id}")
	}
}

find: fun(wanted: i32) -> File
{
	val log = File(100)
	defer printLine("leaving find")
	for i in 0..5
	{
		val file = File(i)
		if i == wanted
			ret file
	}

	ret File(-1)
}

main: fun
{
	val file = find(1)
	printLine("found {file.id}")
}
```

```output
close 0
leaving find
close 100
found 1
close 1
```

## `ret` as an expression

`ret` is an expression of type [`never`](never.md), so it can fill a `match` arm whose other arms give values. It cannot be stored.

Code right after a `ret` never runs.

```celvi
~ mod example
~
~ use std.io.printLine
~
halve: fun(n: i32) -> i32
{
	val even = match n % 2
	{
		0 => n
		else => ret -1
	}

	ret even / 2
}

main: fun
{
	printLine("{halve(10)} {halve(7)}")
}
```

```output
5 -1
```

## Lambdas, constructors, and destructors

Inside a [lambda](lambdas.md), `ret` ends the lambda, not the function around it.

In a constructor or a destructor, `ret` without a value ends it early.

## Exit codes

In `main`, a `ret` without a value ends the program with exit code 0. When `main` returns an `i32`, the value of its `ret` is the program's exit code.

## Diagnostics

| Message | Cause |
| --- | --- |
| Not all paths return a value | A path through a function with a result type does not end in `ret` or in something that never finishes. |
| 'answer' must return a value | A `ret` without a value is in a function with a result type. |
| Cannot convert type 'bool' to 'i32' | The value does not convert to the result type. |
| Cannot return a value from 'greet' | A `ret` with a value is in a function without a result type. |
| 'greet' doesn't return a value | A call to a function without a result type is used as a value. |
| Redundant 'own' | `ret own name` is written. This is a hint. |
| 'never' can only be a return type | A `ret` expression is stored. |
| Cannot use 'ret' in 'defer' | A `ret` is inside a `defer`. |
| Cannot return from 'stop' | A function whose result type is `never` has a `ret`. |
| Unreachable code | Code comes right after a `ret`. This is a warning. |

## See also

- [Results and `ret`](../functions.md#results-and-ret) in the guide
- [Expression bodies](../functions.md#expression-bodies) and [Results and exit codes](../functions.md#results-and-exit-codes) in the guide
- [`fun`](fun.md), [`defer`](defer.md), [`never`](never.md), [`own`](own.md)
