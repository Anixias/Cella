# `?`

Postfix `?` unwraps a value, or returns early from the function that wrote it.

```celvi
~ mod example
~
~ use std.io.printLine
use std.Option

half: fun(n: i32) -> Option[i32]
{
	if n % 2 != 0
		ret none
	ret some(n / 2)
}

quarter: fun(n: i32) -> Option[i32]
{
	val h = half(n)?
	ret some(half(h)?)
}

main: fun
{
	printLine("{quarter(8) is some(2)} {quarter(6) is none}")
}
```

```output
true true
```

## Syntax

```forms
value?

?: op(own self) -> Type => expression

?: op(own self)
{
	statements
}
```

## Operands

`x?` works on any type that declares a `?` operator, such as the standard library's `Option[T]`, `Result[T, E]`, and `Result[E]`.

`Option[T]` gives the value of a `some`, and returns `none`. `Result[T, E]` gives the value of an `ok`, and returns `err` with the error.

`?` takes its operand over. The operand is copied if it copies and moved otherwise, so a variable used with `?` cannot be used again. `?` cannot take a value through a pointer.

## Early return

The operator's body runs in the function that wrote `x?`. Its value is the value of `x?`, and a `ret` in it returns from that function. In a [lambda](lambdas.md), `?` returns from the lambda.

What the body returns must suit the function's result type. `none` suits any `Option`, and `err(error)` suits any `Result` whose error type the error converts to. Anywhere else is an error, including a function without a result such as `main`.

An early return through `?` is a `ret`. The [`defer`](defer.md) statements of the blocks it leaves run, and the variables declared so far are destroyed, in reverse order. Nothing after the `?` runs, so in `parse(a)? + parse(b)?`, `parse(b)` does not run when `parse(a)` fails.

`?` cannot be used inside a `defer`.

```celvi
~ mod example
~
~ use std.io.printLine
use std.Result

parse: fun(n: i32) -> Result[i32, i32]
{
	if n < 0
		ret err(n)
	ret ok(n * 2)
}

sum: fun(a: i32, b: i32) -> Result[i32, i32]
{
	defer printLine("checked {a} {b}")
	ret ok(parse(a)? + parse(b)?)
}

main: fun
{
	val good = sum(1, 2)
	val bad = sum(-1, 2)
	printLine("{good is ok(6)} {bad is err(-1)}")
}
```

```output
checked 1 2
checked -1 2
true true
```

## In expressions

`?` is a postfix operator, so it binds tighter than prefix ones. `-find(3)?` is `-(find(3)?)`.

A `?` with a result can stand as a statement, and its result is dropped, as for a call. A `?` without a result, like `Result[E]`'s, is a statement and has no value.

## Declaring `?`

A type declares `?: op(own self) -> T` with an `=>` body, or `?: op(own self)` without a result and with any body. The operator takes `own self` and nothing else, and has no type parameters of its own. A trait cannot require it.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use '?' on 'i32' | The operand's type declares no `?` operator. |
| Cannot use '?' on 'Option[i32]' in 'plain' | What the operator returns does not suit the function's result type. A note says what the function returns. |
| Cannot use '?' in 'defer' | `?` is used inside a `defer`. |
| Cannot use moved values | A variable is used again after `?` took its value. |
| Cannot move 'Option[File]' values implicitly | `?` takes a value through a pointer. |
| 'flush()?' doesn't return a value | A `?` without a result is used as a value. |
| Cannot take 'self' in '?' operators | A `?` operator takes `self` instead of `own self`. |
| '?' operators must have an expression body | A `?` operator with a result has a block body. |
| Cannot declare '?' operators in traits | A trait declares a `?` operator. |

## See also

- [The `?` operator](../operators.md#the-operator) in the guide
- [Operators and precedence](operators.md), [`ret`](ret.md), [`defer`](defer.md), [`op`](op.md)
- [Option](celvi-std:std/Option) and [Result](celvi-std:std/Result) in the standard library
