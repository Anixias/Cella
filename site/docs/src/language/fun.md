# `fun`

`fun` declares a function, a named piece of code that takes parameters and may return a result.

## Forms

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

## Rules

- Functions are declared at the top level of a file or in a type's body, in any order. A function body can't declare another function, "Cannot nest 'fun' declarations"; a [lambda](lambdas.md) takes its place.
- A function without parameters leaves out the parentheses. Empty ones get the hint "Redundant '()'". A call always has parentheses.
- Each parameter is `name: Type`, and names can't repeat: "Parameter 'a' is declared more than once". `_` names a parameter the body doesn't use.
- A parameter holds its own copy of the argument, or the argument itself, moved in, when its type can't be copied. The body can change it, and the caller's value stays as it was. To work on the caller's variable, a function takes a [`ptr[T]` or an `imm[T]`](ptr.md).
- `= value` after a parameter's type is its default, and a call can leave out trailing parameters that have one. A default must be a constant, such as a literal, a named constant, an enum case, `null`, a function's name or a call to a constant function: "The default value of 'high' must be a constant". Every parameter after one with a default needs one too: "Cannot take parameters without defaults after parameters with defaults".
- `-> Type` gives the result. Every path must end in `ret` with a value, or in something that never finishes: "Not all paths return a value", "'answer' must return a value". A [`never`](never.md) result means the function never returns.
- Without `->`, the function returns nothing. `ret` can't have a value there, "Cannot return a value from 'greet'", and a call to it isn't a value: "'greet' doesn't return a value". A function with a result can be called as a statement, which drops the result.
- `=> expression` is a body of one expression. With a result, the expression is the result; without one, the expression runs and its value is dropped. A long expression wraps after `=>`.
- Functions can share a name when their parameters differ in number or type. A call picks the overload its arguments fit best, preferring an exact match and then the cheapest conversions: "Call to 'pick' is ambiguous", "No overload of 'scale' accepts these arguments".
- Overloads that a call could reach the same way are errors on every declaration involved. Parameter names and results don't tell overloads apart, but pointer types do, so `i32`, `ptr[i32]` and `imm[i32]` are three parameter types:
  - the same parameter types: "'area' is declared more than once with the same signature";
  - only the result differs: "'parse' overloads cannot differ only in return type";
  - defaults let one call reach both: "'log' overloads cannot accept the same arguments".
- A function that calls itself on every path gets the warning "'count' recurses forever", from the `EndlessRecursion` lint.
- In a type's body, a function whose first parameter is `self` is a method, called on a value as `value.name()`. `self` can only read the value, `mut self` can change it, and `own self` takes it over. A method with `self` and one with `mut self` can share parameters, and the value's mutability picks one; any other pair is "'Counter.read' overloads cannot differ only in receivers". `self` outside a type is "Cannot take 'self' outside types".
- A function in a type's body without `self` is a static function, called through the type as `Type.name()`. The two can share a name, but a static function can't be called through a value, a method can't be called through the type, and a static function has no `self`: "Cannot use static functions through values", "Cannot use methods through types", "Cannot use 'self' in static functions".
- A function's name without a call is a function value; see [Lambdas](lambdas.md) and [Function types](function-types.md). Defaults don't carry over to it: a call through it passes every argument.
- A last parameter written `...name: Type` takes any number of arguments, and `...` alone does in `ext` functions; see [Variadic functions](../variadics.md).
- Type and value parameters go after the name, as in `pick[T]: fun(a: T, b: T) -> T` ([Type parameters](type-parameters.md)). `const fun` declares a [constant function](../constant-functions.md), and [`when`](when.md) after the signature keeps a function only in some builds.
- A program starts in `main`, which can be in any module. A program needs exactly one: "The program has no 'main' function", "The program has more than one 'main' function".
- `main` takes no parameters, a `ptr[str]` and a `usize`, or one parameter of a type that can be built from those two: "'main' must take no parameters, 'ptr[str]' and 'usize', or one parameter that meets 'new(ptr[str], usize)'". The first argument, at index 0, is the program's path.
- `main` returns nothing, an `i32` that becomes the exit code, or `never`: "'main' must return 'i32', 'never' or nothing". It can't have type parameters, "Cannot declare type parameters on 'main'", or default values: "Cannot give 'main' parameters default values".
- `celvi build --entry module.function` and `celvi run --entry module.function` start the program in another function instead. It must be `pub`, "'tools.check' must be 'pub'", and take no parameters.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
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

show: fun(n: i32) => printf("i32 %d\n", n)
show: fun(n: f64) => printf("f64 %.1f\n", n)

sign: fun(n: i32) -> i32
{
	if n < 0
		ret -1

	ret i32(n > 0)
}

main: fun
{
	var r = Rect.square(2)
	r.grow()
	r.grow(2)
	show(r.area())
	show(2.5)
	show(sign(-7))
}
```

```output
i32 25
f64 2.5
i32 -1
```

## See also

- [Functions](../functions.md) in the guide
- [Methods](../methods.md#methods) and [static functions](../methods.md#static-functions) in the guide
- [The `main` function](../functions.md#the-main-function)
- [`op`](op.md), [`ret`](ret.md), [Calls](calls.md), [Lambdas](lambdas.md)
