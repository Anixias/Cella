# Calls

A call runs a function, a method or a function value, passing it arguments in parentheses.

## Forms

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

## Rules

- A call always has parentheses, even with no arguments. A function's name without them is a [function value](function-types.md).
- Arguments fill the parameters from the left, by position; there are no named arguments. The count must match: "'area' takes 2 arguments", or "'greet' takes 0 to 2 arguments" with defaults. Each argument must convert to its parameter's type: "Cannot convert type 'string literal' to 'i32'".
- An argument is passed by value: copied, or moved when its type can't be copied. To let a function change a variable, pass its address with [`@`](address.md) to a pointer parameter.
- A call can leave out trailing parameters that have defaults, but can't skip one and pass a later one. A default is a constant, such as a literal, a named constant, an enum case, a call to a [constant function](../constant-functions.md), `null` or a function's name: "The default value of 'high' must be a constant". Every parameter after one with a default needs one too: "Cannot take parameters without defaults after parameters with defaults".
- Among overloads, a call considers those that take that many arguments and accept each one, and picks the one whose arguments need the cheapest conversions: an exact match costs nothing, and a conversion to a narrower type costs less than one to a wider type. A literal takes the type of the overload it fits best, so `5` goes to an `i32` overload and `5000000000` to an `i64` one.
- A plain overload whose parameter types match exactly wins over a generic one, and a generic overload wins over a plain one that needs a conversion.
- When the best overloads tie: "Call to 'pick' is ambiguous", with a note for each candidate. When none fits: "No overload of 'scale' accepts these arguments".
- `value.method(arguments)` passes `value` as the receiver, without `@`. A `mut self` method needs a value that can change: "Cannot modify values". On a value that isn't stored, such as `Counter(5).next()`, the value is kept in a variable without a name until the end of the block, as with [`@`](address.md).
- A method is called through a value and a static function through its type: "Cannot use static functions through values", "Cannot use methods through types". Inside a type, a static function needs no type name, but a method still needs a receiver: "Cannot call methods without a receiver".
- `.` looks through one pointer, so `pointer.method()` calls the method on the value it points to. Through an `imm`, a `mut self` method is "Cannot write through read-only pointers".
- A function of another module is called through the module's name, as in `geometry.area(2, 3)`, unless a [`use`](use.md) line imports it.
- A function value is called like a function. Defaults belong to the declaration, not the value, so such a call passes every argument: "'f' takes 2 arguments". Calling something that isn't a function: "Cannot call a value of type 'i32'".
- `Type.operator(operands)` calls a declared or built-in operator like a static function, as in `Point.-(p)` or `i32.+(1, 2)`. An operator can't be called through a value: "Cannot call '-' through a value".
- `...value` spreads a value into a typed variadic parameter, as the whole variadic part of the call.
- The function or receiver is evaluated first, then the arguments from left to right, then the call runs. A receiver or an `@` argument runs its own expressions, such as an index, in its turn, but reaches its place only when the call starts, after all the arguments.
- A call to a function with a result can stand as a statement, and its result is dropped. A call to one without a result isn't a value: "'show' doesn't return a value".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Counter: rec
{
	count: i32

	add: fun(mut self, amount: i32 = 1) => self.count += amount
}

show: fun(n: i32) => printf("i32 %d\n", n)
show: fun(n: i64) => printf("i64 %lld\n", n)
show: fun(n: i32, width: i32) => printf("%*d\n", width, n)

trace: fun(name: cstr, value: i32) -> i32
{
	printf("%s ", name)
	ret value
}

sum: fun(a: i32, b: i32, c: i32) -> i32 => a + b + c

main: fun
{
	val small: i16 = 7
	val count: u32 = 8
	show(small)
	show(count)
	show(5000000000)
	show(42, 6)

	var counter = Counter(0)
	counter.add()
	val pointer = @counter
	pointer.add(10)
	printf("%d\n", counter.count)

	val total = sum(trace("a", 1), trace("b", 2) * trace("c", 3), trace("d", 4))
	printf("= %d\n", total)
	val f = sum
	printf("%d\n", f(1, 2, 3))
}
```

```output
i32 7
i64 8
i64 5000000000
    42
11
a b c d = 11
6
```

## See also

- [Functions](../functions.md) and [Evaluation order](../functions.md#evaluation-order) in the guide
- [`fun`](fun.md), [Function types](function-types.md), [Lambdas](lambdas.md), [`@` and `*`](address.md)
- [Overloading](../functions.md#overloading), [Calling through pointers](../methods.md#calling-through-pointers) and [Spreading](../variadics.md#spreading) in the guide
