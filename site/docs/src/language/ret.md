# `ret`

`ret` ends the function it's in and returns to the caller, with a value or without one.

## Forms

```forms
ret value
ret
name: fun(parameters) -> Type => expression
```

## Rules

- In a function with a result type, every path must end in `ret` with a value, or in something that never finishes, such as an endless `loop` or a call to a `never` function: "Not all paths return a value". A `ret` without a value there is "'answer' must return a value".
- The value converts to the result type as an assignment would: "Cannot convert type 'bool' to 'i32'".
- A function without a result type runs to its end or to a `ret` without a value. A value there is an error, "Cannot return a value from 'greet'", and so is using a call to it as a value: "'greet' doesn't return a value".
- An expression body, `=> expression`, needs no `ret`. In a function with a result, the expression is the result; in one without, its value, if any, is thrown away.
- `ret` computes its value first. Then the `defer` statements and the destructors of the scopes it leaves run, from the innermost scope out, and the function returns.
- The value moves to the caller. A returned local isn't destroyed when the function ends, and returning a field moves just that field, so the rest of the value is destroyed as usual. `ret own name` is accepted, with the hint "Redundant 'own'".
- `ret` is an expression of type [`never`](never.md), so it can fill a `match` arm whose other arms give values. It can't be stored: "'never' can only be a return type".
- Inside a [lambda](lambdas.md), `ret` ends the lambda, not the function around it.
- `ret` can't leave a `defer`: "Cannot use 'ret' in 'defer'". A function whose result type is `never` can't return at all: "Cannot return from 'stop'".
- In a constructor or a destructor, `ret` without a value ends it early.
- In `main`, a `ret` without a value ends the program with exit code 0. When `main` returns an `i32`, the value of its `ret` is the program's exit code.
- Code right after a `ret` never runs, and gets the warning "Unreachable code".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
File: own rec
{
	id: i32

	drop: op
	{
		printf("close %d\n", self.id)
	}
}

find: fun(wanted: i32) -> File
{
	val log = File(100)
	defer printf("leaving find\n")
	for i in 0..5
	{
		val file = File(i)
		if i == wanted
			ret file
	}

	ret File(-1)
}

halve: fun(n: i32) -> i32
{
	val even = match n % 2
	{
		0 => n
		else => ret -1
	}

	ret even / 2
}

square: fun(n: i32) -> i32 => n * n

main: fun -> i32
{
	val file = find(1)
	printf("found %d\n", file.id)
	printf("%d %d %d\n", halve(10), halve(7), square(4))
	ret 2
}
```

```output
close 0
leaving find
close 100
found 1
5 -1 16
close 1
```

## See also

- [Results and `ret`](../functions.md#results-and-ret) in the guide
- [Expression bodies](../functions.md#expression-bodies) and [Results and exit codes](../functions.md#results-and-exit-codes) in the guide
- [`fun`](fun.md), [`defer`](defer.md), [`never`](never.md), [`own`](own.md)
