# `?`

Postfix `?` unwraps a value, or returns early from the function that wrote it.

## Forms

```forms
value?

?: op(own self) -> Type => expression

?: op(own self)
{
	statements
}
```

## Rules

- `x?` works on any type that declares a `?` operator, such as the standard library's `Option[T]`, `Result[T, E]` and `Result[E]`. On any other type: "Cannot use '?' on 'i32'".
- The operator's body runs in the function that wrote `x?`. Its value is the value of `x?`, and a `ret` in it returns from that function. `Option[T]` gives the value of a `some` and returns `none`; `Result[T, E]` gives the value of an `ok` and returns `err` with the error.
- What the body returns must suit the function's result type. `none` suits any `Option`, and `err(error)` any `Result` whose error type the error converts to. Anywhere else, including a function without a result such as `main`: "Cannot use '?' on 'Option[i32]' in 'plain'", with a note saying what the function returns.
- In a [lambda](lambdas.md), `?` returns from the lambda.
- An early return through `?` is a `ret`: the [`defer`](defer.md) statements of the blocks it leaves run, and the variables declared so far are destroyed, in reverse order. Nothing after the `?` runs, so in `parse(a)? + parse(b)?`, `parse(b)` doesn't run when `parse(a)` fails.
- `?` can't be used inside a `defer`: "Cannot use '?' in 'defer'".
- `?` takes its operand over: a copy if it copies, and moved otherwise, so a variable used with `?` can't be used again: "Cannot use moved values". It can't take a value through a pointer: "Cannot move 'Option[File]' values implicitly".
- `?` is a postfix operator, so it binds tighter than prefix ones: `-find(3)?` is `-(find(3)?)`.
- A `?` with a result can stand as a statement, and its result is dropped, as for a call. A `?` without a result, like `Result[E]`'s, is a statement and has no value: "'flush()?' doesn't return a value".
- A type declares `?: op(own self) -> T` with an `=>` body, or `?: op(own self)` without a result and with any body. It takes `own self` and nothing else, has no type parameters of its own, and can't be required by a trait: "Cannot take 'self' in '?' operators", "'?' operators must have an expression body", "Cannot declare '?' operators in traits".

## Example

```celvi
~ mod example
~
use std.Option
use std.Result

~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
half: fun(n: i32) -> Option[i32]
{
	if n % 2 != 0
		ret none
	ret some(n / 2)
}

quarter: fun(n: i32) -> Option[i32]
{
	defer printf("checked %d\n", n)
	val h = half(n)?
	ret some(half(h)?)
}

parse: fun(n: i32) -> Result[i32, i32]
{
	if n < 0
		ret err(n)
	ret ok(n * 2)
}

sum: fun(a: i32, b: i32) -> Result[i32, i32] => ok(parse(a)? + parse(b)?)

main: fun
{
	printf("%d %d\n", quarter(8) is some(2), quarter(6) is none)
	printf("%d %d\n", sum(1, 2) is ok(6), sum(-1, 2) is err(-1))
}
```

```output
checked 8
checked 6
1 1
1 1
```

## See also

- [The `?` operator](../operators.md#the-operator) in the guide
- [Operators and precedence](operators.md), [`ret`](ret.md), [`defer`](defer.md), [`op`](op.md)
- [Option](celvi-std:std/Option) and [Result](celvi-std:std/Result) in the standard library
