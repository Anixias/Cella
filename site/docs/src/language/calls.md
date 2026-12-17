# Calls

A call runs a function, a method, or a function value, passing it arguments in parentheses.

```celvi
~ mod example
~
~ use std.io.printLine
~
area: fun(width: i32, height: i32) -> i32 => width * height

main: fun
{
	printLine("{area(3, 4)}")
}
```

```output
12
```

## Syntax

```forms
function(argument, argument)
function()
module.function(arguments)
value.method(arguments)
Type.function(arguments)
Type.operator(operands)
functionValue(arguments)
function(arguments, ...values)
```

## Arguments

A call always has parentheses, even with no arguments. A function's name without them is a [function value](function-types.md).

Arguments fill the parameters from the left, by position. There are no named arguments. The count must match, and each argument must convert to its parameter's type.

An argument is passed by value. It is copied, or moved when its type cannot be copied. A function that changes a caller's variable takes a pointer parameter, and the call passes the variable's address with [`@`](address.md).

`...value` spreads a value into a typed variadic parameter, as the whole variadic part of the call.

## Default values

A call can leave out trailing parameters that have defaults, but cannot skip one and pass a later one.

A default is a constant, such as a literal, a named constant, an enum case, a call to a [constant function](../constant-functions.md), `null`, or a function's name. Every parameter after one with a default needs one too.

```celvi
~ mod example
~
~ use std.io.printLine
~
greet: fun(name: str = "world", mark: str = "!")
{
	printLine("Hello, {name}{mark}")
}

main: fun
{
	greet()
	greet("Celvi")
	greet("Celvi", "?")
}
```

```output
Hello, world!
Hello, Celvi!
Hello, Celvi?
```

## Overloads

Among overloads, a call considers those that take that many arguments and accept each one. It picks the one whose arguments need the cheapest conversions. An exact match costs nothing, and a conversion to a narrower type costs less than one to a wider type.

A literal takes the type of the overload it fits best, so `5` goes to an `i32` overload and `5000000000` to an `i64` one.

A plain overload whose parameter types match exactly wins over a generic one. A generic overload wins over a plain one that needs a conversion.

```celvi
~ mod example
~
~ use std.io.printLine
~
show: fun(n: i32) => printLine("i32 {n}")
show: fun(n: i64) => printLine("i64 {n}")
show: fun(n: i32, label: str) => printLine("{label} {n}")

main: fun
{
	val small: i16 = 7
	val count: u32 = 8
	show(small)
	show(count)
	show(5)
	show(5000000000)
	show(42, "answer")
}
```

```output
i32 7
i64 8
i32 5
i64 5000000000
answer 42
```

When the best overloads tie, the call is ambiguous. When none fits, the call is an error.

## Methods and static functions

`value.method(arguments)` passes `value` as the receiver, without `@`. A `mut self` method needs a value that can change. On a value that is not stored, such as `Counter(5).next()`, the value is kept in a variable without a name until the end of the block, as with [`@`](address.md).

A method is called through a value, and a static function through its type. Inside a type, a static function needs no type name, but a method still needs a receiver.

`.` looks through one pointer, so `pointer.method()` calls the method on the value it points to. A `mut self` method cannot be called through an `imm`.

```celvi
~ mod example
~
~ use std.io.printLine
~
Counter: rec
{
	count: i32

	add: fun(mut self, amount: i32 = 1) => self.count += amount
}

main: fun
{
	var counter = Counter(0)
	counter.add()
	val pointer = @counter
	pointer.add(10)
	printLine("{counter.count}")
}
```

```output
11
```

## Other callees

A function of another module is called through the module's name, as in `geometry.area(2, 3)`, unless a [`use`](use.md) line imports it.

A function value is called like a function. Defaults belong to the declaration, not the value, so such a call passes every argument. A value that is not a function cannot be called.

`Type.operator(operands)` calls a declared or built-in operator like a static function, as in `Point.-(p)` or `i32.+(1, 2)`. An operator cannot be called through a value.

```celvi
~ mod example
~
~ use std.io.printLine
~
sum: fun(a: i32, b: i32, c: i32) -> i32 => a + b + c

main: fun
{
	val f = sum
	printLine("{f(1, 2, 3)} {i32.+(1, 2)}")
}
```

```output
6 3
```

## Results

A call to a function with a result can stand as a statement, and its result is dropped. A call to a function without a result is not a value.

## Evaluation order

The function or receiver is evaluated first, then the arguments from left to right, and then the call runs. A receiver or an `@` argument runs its own expressions, such as an index, in its turn. It reaches its place only when the call starts, after all the arguments.

```celvi
~ mod example
~
~ use std.io.print
~ use std.io.printLine
~
trace: fun(name: str, value: i32) -> i32
{
	print("{name} ")
	ret value
}

sum: fun(a: i32, b: i32, c: i32) -> i32 => a + b + c

main: fun
{
	val total = sum(trace("a", 1), trace("b", 2) * trace("c", 3), trace("d", 4))
	printLine("= {total}")
}
```

```output
a b c d = 11
```

## Diagnostics

| Message | Cause |
| --- | --- |
| 'area' takes 2 arguments | A call has the wrong number of arguments. |
| 'greet' takes 0 to 2 arguments | The same, for a function with defaults. |
| Cannot convert type 'string literal' to 'i32' | An argument does not convert to its parameter's type. |
| The default value of 'high' must be a constant | A default is not a constant. |
| Cannot take parameters without defaults after parameters with defaults | A parameter without a default follows one with a default. |
| Call to 'pick' is ambiguous | The best overloads tie. A note names each candidate. |
| No overload of 'scale' accepts these arguments | No overload fits the arguments. |
| Cannot modify values | A `mut self` method is called on a value that cannot change. |
| Cannot use static functions through values | A static function is called through a value. |
| Cannot use methods through types | A method is called through its type. |
| Cannot call methods without a receiver | A method is called inside its type without a receiver. |
| Cannot write through read-only pointers | A `mut self` method is called through an `imm`. |
| 'f' takes 2 arguments | A call through a function value leaves out an argument. |
| Cannot call a value of type 'i32' | Something that is not a function is called. |
| Cannot call '-' through a value | An operator is called through a value. |
| 'show' doesn't return a value | A call to a function without a result is used as a value. |

## See also

- [Functions](../functions.md) and [Evaluation order](../functions.md#evaluation-order) in the guide
- [`fun`](fun.md), [Function types](function-types.md), [Lambdas](lambdas.md), [`@` and `*`](address.md)
- [Overloading](../functions.md#overloading), [Calling through pointers](../methods.md#calling-through-pointers) and [Spreading](../variadics.md#spreading) in the guide
