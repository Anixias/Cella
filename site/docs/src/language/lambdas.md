# Lambdas

A lambda is a function without a name, written in the middle of an expression. One that uses the variables around it is a closure.

```celvi
~ mod example
~
~ use std.io.printLine
~
twice[F: fun[i32 -> i32]]: fun(f: F, x: i32) -> i32 => f(f(x))

main: fun
{
	val step = 3
	val add = fun(x: i32) -> i32 => x + step
	printLine("{twice(add, 1)} {twice(fun(x) => x * 10, 1)}")
}
```

```output
7 100
```

## Syntax

```forms
fun(name, name) => expression
fun(name: Type) -> Type => expression
fun(name)
{
	statements
}
fun => expression
fun -> Type
{
	statements
}
```

## Parameters and results

A lambda without parameters leaves out the parentheses. Empty parentheses are redundant.

An expression body's value is the result. A block body returns with `ret`, which leaves the lambda, not the function around it.

## Inferred types

Where a parameter's type, a variable's declared type, or a type parameter's constraint expects a function type, the lambda takes its parameter types and result type from it. Types written in the lambda must match. A lambda with other parameter types keeps its own type, which returns nothing without `-> Type`.

A lambda stored in a local without a type takes its parameter types from the lambda or from the local's later uses. Without `-> Type` it returns nothing, and a value as its body is thrown away.

In a call to a generic function, a lambda with an expression body can settle a type parameter through its result. A block body cannot.

## Captures

A lambda captures the local variables and parameters it uses, by value, when it is made. A later change to the variable does not reach the lambda.

A captured value that copies is copied. One that cannot be copied moves into the lambda, so the function cannot use it afterward, and it is destroyed with the lambda. The lambda cannot move it out.

A captured `var` or parameter can be changed inside. The change stays in the lambda's copy and lasts from one call to the next.

A lambda cannot change its copy of a local that the function uses later. A captured `val` cannot be changed.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var step = 3
	val add = fun(x: i32) -> i32 => x + step
	step = 100

	var count = 0
	val next = fun -> i32
	{
		count += 1
		ret count
	}

	next()
	printLine("{add(1)} {next()} {step}")
}
```

```output
4 2 100
```

A lambda changes a variable outside through a captured pointer to it. The compiler does not check that the variable outlives the lambda.

A lambda that uses `self` captures a copy of the value, so `self`'s type must copy.

A lambda copies when everything it captured copies, and the copy has captured values of its own. Otherwise it moves.

## Lambda types

A lambda without captures is a function value, of type `fun[...]`, and fits any function type with its signature.

A lambda with captures has a type of its own, the size of what it captured, which has no name. It does not fit a `fun[...]`, and two of them never share a type.

A function's name without a call is a value of its function type. For an overloaded name, the expected type picks the overload.

## Taking any callable

A parameter `f: F` with `[F: fun[A -> R]]` takes anything that can be called that way: a function, an `ext fun`, or a lambda. The call goes straight to its code. A generic record keeps one in a field of type `F`.

`dyn[fun[A -> R]]` is a trait object for any function or lambda with that signature, so `@` of lambdas of different types gives one type. It is called like the lambda, as in `f(x)`. Owning a lambda of any type, as when returning one, takes a box such as the standard library's [`DynBox`](celvi-std:std/mem/DynBox).

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val step = 100
	val show = fun(x: i32) { printLine("show {x}") }
	val scaled = fun(x: i32) { printLine("scaled {x * step}") }
	val handlers: array[dyn[fun[i32]], 2] = [@show, @scaled]
	for handler in handlers
		handler(2)
}
```

```output
show 2
scaled 200
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Redundant '()' | A lambda without parameters has empty parentheses. This is a hint. |
| 'fun[i32 -> i32]' takes one parameter | A lambda has more or fewer parameters than the expected function type. |
| Cannot convert type 'fun[i64]' to 'fun[i32 -> i32]' | A lambda's parameter types differ from the expected function type's, so it keeps its own type. |
| Cannot infer the type of 'x' | Neither a lambda in a local without a type nor the local's uses give a parameter's type. |
| Cannot infer the return type | A type parameter depends on the result of a lambda with a block body. |
| Cannot move captured variables | A lambda moves a captured value out. |
| Cannot write captured copies of locals used later | A lambda changes a captured variable that the function uses afterward. |
| Cannot reassign values | A lambda changes a captured `val`. |
| Cannot copy 'File' | A lambda uses `self` of a type that does not copy. |
| Cannot convert a lambda with captures to 'fun[-> i32]' | A lambda with captures is used as a `fun[...]`. |
| Cannot convert between different lambdas | One lambda with captures is used as the type of another. |
| Reference to 'half' is ambiguous | An overloaded function's name is a value, and nothing picks the overload. |
| No overload of 'half' matches 'fun[i32 -> i64]' | No overload fits the expected function type. |

## See also

- [Lambdas](../closures.md#lambdas) and [Captures](../closures.md#captures) in the guide
- [Taking a callback](../closures.md#taking-a-callback) in the guide
- [Function types](function-types.md), [`dyn`](dyn.md), [`fun`](fun.md), [`ret`](ret.md)
