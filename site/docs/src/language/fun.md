# `fun`

`fun` declares a function, a named piece of code that takes parameters and may return a result.

```celvi
~ mod example
~
~ use std.io.printLine
~
square: fun(n: i32) -> i32 => n * n

clamp: fun(n: i32, low: i32, high: i32) -> i32
{
	if n < low
		ret low

	if n > high
		ret high

	ret n
}

main: fun
{
	printLine("{square(4)} {clamp(15, 0, 10)}")
}
```

```output
16 10
```

## Syntax

```forms
name: fun(parameter: Type, parameter: Type = value) -> Type
{
	body
}

name: fun(parameters) -> Type => expression

name: fun
{
	body
}
```

In a type's body:

```forms
name: fun(self, parameters) -> Type
name: fun(mut self, parameters) -> Type
name: fun(own self, parameters) -> Type
name: fun(parameters) -> Type
```

## Declarations

Functions are declared at the top level of a file or in a type's body, in any order. A function body cannot declare another function. A [lambda](lambdas.md) takes its place.

A function without parameters leaves out the parentheses, and empty ones get a hint. A call always has parentheses.

Type and value parameters go after the name, as in `pick[T]: fun(a: T, b: T) -> T`, and [Type parameters](type-parameters.md) describes them. `const fun` declares a [constant function](../constant-functions.md), and [`when`](when.md) after the signature keeps a function only in some builds.

## Parameters

Each parameter is `name: Type`, and two parameters cannot share a name. `_` names a parameter the body does not use.

A parameter holds its own copy of the argument, or the argument itself, moved in, when its type cannot be copied. The body can change it, and the caller's value stays as it was. To work on the caller's variable, a function takes a [`ptr[T]` or an `imm[T]`](ptr.md).

`= value` after a parameter's type is its default, and a call can leave out trailing parameters that have one. A default must be a constant, such as a literal, a named constant, an enum case, `null`, a function's name, or a call to a constant function. Every parameter after one with a default needs one too.

```celvi
~ mod example
~
~ use std.io.printLine
~
grow: fun(size: i32, amount: i32 = 1) -> i32
{
	size += amount
	ret size
}

main: fun
{
	val size = 10
	printLine("{grow(size)} {grow(size, 5)} {size}")
}
```

```output
11 15 10
```

A last parameter written `...name: Type` takes any number of arguments, and `...` alone does in `ext` functions. [Variadic functions](../variadics.md) describes them.

## Results

`-> Type` gives the result. Every path must end in `ret` with a value, or in something that never finishes. A [`never`](never.md) result means the function never returns.

Without `->`, the function returns nothing. Its `ret` cannot have a value, and a call to it is not a value. A function with a result can be called as a statement, which drops the result.

`=> expression` is a body of one expression. With a result, the expression is the result. Without one, the expression runs and its value is dropped. A long expression wraps after `=>`.

A function that calls itself on every path gets a warning from the `EndlessRecursion` lint.

## Overloads

Functions can share a name when their parameters differ in number or type. A call picks the overload its arguments fit best, preferring an exact match and then the cheapest conversions.

```celvi
~ mod example
~
~ use std.io.printLine
~
show: fun(n: i32) => printLine("i32 {n}")
show: fun(n: f64) => printLine("f64 {n}")

main: fun
{
	show(25)
	show(2.5)
}
```

```output
i32 25
f64 2.5
```

Overloads that a call could reach the same way are errors on every declaration involved. That is the case when they have the same parameter types, when only their results differ, or when defaults let one call reach both. Parameter names and results do not tell overloads apart, but pointer types do, so `i32`, `ptr[i32]`, and `imm[i32]` are three parameter types.

## Methods and static functions

In a type's body, a function whose first parameter is `self` is a method, called on a value as `value.name()`. `self` can only read the value, `mut self` can change it, and `own self` takes it over. Outside types, a function cannot take `self`.

A method with `self` and one with `mut self` can share parameters, and the value's mutability picks one. Any other pair that differs only in receivers is an error.

A function in a type's body without `self` is a static function, called through the type as `Type.name()`. A method and a static function can share a name. A static function cannot be called through a value and has no `self`, and a method cannot be called through the type.

```celvi
~ mod example
~
~ use std.io.printLine
~
Rect: rec
{
	width: i32
	height: i32

	square: fun(side: i32) -> Rect => Rect(side, side)

	area: fun(self) -> i32 => self.width * self.height

	grow: fun(mut self, amount: i32 = 1)
	{
		self.width += amount
		self.height += amount
	}
}

main: fun
{
	var rect = Rect.square(2)
	rect.grow()
	rect.grow(2)
	printLine("{rect.area()}")
}
```

```output
25
```

## Function values

A function's name without a call is a function value, as [Lambdas](lambdas.md) and [Function types](function-types.md) describe. Defaults do not carry over to it, so a call through it passes every argument.

## `main`

A program starts in `main`, which can be in any module. A program has exactly one.

`main` takes no parameters, a `ptr[str]` and a `usize`, or one parameter of a type that can be built from those two. The first argument, at index 0, is the program's path.

`main` returns nothing, an `i32` that becomes the exit code, or `never`. It cannot have type parameters or default values.

`celvi build --entry module.function` and `celvi run --entry module.function` start the program in another function instead. That function must be `pub` and take no parameters.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot nest 'fun' declarations | A function body declares a function. |
| Redundant '()' | A function without parameters has empty parentheses. This is a hint. |
| Parameter 'a' is declared more than once | Two parameters share a name. |
| The default value of 'high' must be a constant | A default is not a constant. |
| Cannot take parameters without defaults after parameters with defaults | A parameter without a default follows one with a default. |
| Not all paths return a value | A path of a function with a result ends without `ret`. |
| 'answer' must return a value | A `ret` in a function with a result has no value. |
| Cannot return a value from 'greet' | A `ret` in a function without a result has a value. |
| 'greet' doesn't return a value | A call to a function without a result is used as a value. |
| Call to 'pick' is ambiguous | A call fits several overloads equally well. |
| No overload of 'scale' accepts these arguments | A call fits no overload. |
| 'area' is declared more than once with the same signature | Overloads have the same parameter types. |
| 'parse' overloads cannot differ only in return type | Overloads differ only in their results. |
| 'log' overloads cannot accept the same arguments | Defaults let one call reach two overloads. |
| 'count' recurses forever | A function calls itself on every path. This is a warning. |
| 'Counter.read' overloads cannot differ only in receivers | Two methods differ only in receivers, and they are not a `self` and a `mut self` method. |
| Cannot take 'self' outside types | A function outside a type takes `self`. |
| Cannot use static functions through values | A static function is called through a value. |
| Cannot use methods through types | A method is called through its type. |
| Cannot use 'self' in static functions | A static function uses `self`. |
| The program has no 'main' function | A program has no `main`. |
| The program has more than one 'main' function | A program has several `main` functions. |
| 'main' must take no parameters, 'ptr[str]' and 'usize', or one parameter that meets 'new(ptr[str], usize)' | `main` takes other parameters. |
| 'main' must return 'i32', 'never' or nothing | `main` has another result. |
| Cannot declare type parameters on 'main' | `main` has type parameters. |
| Cannot give 'main' parameters default values | A parameter of `main` has a default. |
| 'tools.check' must be 'pub' | The function given to `--entry` is not `pub`. |

## See also

- [Functions](../functions.md) in the guide
- [Methods](../methods.md#methods) and [static functions](../methods.md#static-functions) in the guide
- [The `main` function](../functions.md#the-main-function)
- [`op`](op.md), [`ret`](ret.md), [Calls](calls.md), [Lambdas](lambdas.md)
