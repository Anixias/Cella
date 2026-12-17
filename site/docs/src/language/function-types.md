# Function types

A function type, `fun[Parameters -> Result]`, holds a function that takes those parameter types and returns that result.

```celvi
~ mod example
~
~ use std.io.printLine
~
double: fun(x: i32) -> i32 => x * 2

apply: fun(f: fun[i32 -> i32], x: i32) -> i32 => f(x)

main: fun
{
	val twice = double
	printLine("{apply(twice, 5)} {apply(fun(x) => x + 1, 5)}")
}
```

```output
10 6
```

## Syntax

```forms
fun[Type, Type -> Result]
fun[Type]
fun[-> Result]
fun[]
```

C function pointers:

```forms
ext fun[Type, Type -> Result]
ext fun[Type, ... -> Result]
```

Any function or closure with a signature, behind a pointer:

```forms
dyn[fun[Type -> Result]]
```

## Function values

A function's name without a call is a value of its function type, and so is a [lambda](lambdas.md) that captures nothing. Function values can be stored in variables, fields, arrays, and module variables. They can be passed and returned, and are called like functions. An overloaded name stands for the overload whose type is expected.

The parameter types and the result must match exactly, pointers included. A declared function cannot be assigned to.

```celvi
~ mod example
~
~ use std.io.printLine
~
ext
{
	abs: fun(value: i32) -> i32
}

double: fun(x: i32) -> i32 => x * 2

main: fun
{
	val handlers: array[fun[i32 -> i32], 3] = [double, abs, fun(x) => x + 1]
	for handler in handlers
		printLine("{handler(-5)}")
}
```

```output
-10
5
-4
```

## Closures

A `fun[...]` takes 16 bytes, aligned to 8, and holds code only. A lambda with captures has a type of its own, so it does not fit one. A parameter takes closures with a constraint, as in `F: fun[i32 -> i32]`, or as a `dyn[fun[i32 -> i32]]`.

`dyn[fun[...]]` is a [trait object](dyn.md) for any function or closure with that signature. It takes 16 bytes and holds the closure's address and a table. It is called like a function, as in `f(x)`.

```celvi
~ mod example
~
~ use std.io.printLine
~
twice[F: fun[i32 -> i32]]: fun(f: F, x: i32) -> i32 => f(f(x))

main: fun
{
	val offset = 100
	val shift = fun(x: i32) -> i32 => x + offset
	val any: dyn[fun[i32 -> i32]] = @shift
	printLine("{twice(shift, 1)} {any(1)}")
}
```

```output
201 101
```

## No null and no default

A `fun` value always holds a function, so it cannot be `null`. It has no default, since all zero bytes is not a function. A variable of a `fun` type must be given a value before it is used, and `fun` types meet neither `T: default` nor `T: null`.

## Copying and comparison

Function values copy, but do not compare. A `fun[...]` cannot be passed to a variadic function, or appear in an `ext` signature.

## `ext fun`

`ext fun[...]` is a C function pointer, the address of a function that uses C's calling convention. It takes 8 bytes, aligned to 8. Functions declared with `ext fun`, functions from `ext` blocks, any other function named directly, and lambdas that capture nothing give one. It is the type for callbacks that C calls, and `...` makes it a variadic C function.

An `ext fun` value converts to the `fun` type with the same signature, but a `fun` value never becomes an `ext fun`.

Unlike a `fun`, an `ext fun` can be `null`. `null` converts to it, and `==` and `!=` compare it with `null` or with another `ext fun` of its type. A variable declared without a value starts as `null`, and `ext fun` types meet `T: null` and `T: default`. Calling a null one crashes.

```celvi
~ mod example
~
~ use std.io.printLine
~
ext
{
	qsort: fun(base: ptr, count: usize, size: usize, compare: ext fun[imm, imm -> i32])
}

compare: ext fun(a: imm, b: imm) -> i32 => *imm[i32](a) - *imm[i32](b)

main: fun
{
	var values = [30, 10, 20]
	qsort(@values, values.length, sizeOf(i32), compare)
	var callback: ext fun[imm, imm -> i32]
	printLine("{values[0]} {values[1]} {values[2]} {callback == null}")
}
```

```output
10 20 30 true
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot convert type 'fun[imm[i32]]' to 'fun[ptr[i32]]' | Two function types differ in a parameter or the result. |
| Cannot convert a lambda with captures to 'fun[-> i32]' | A lambda with captures is used as a `fun[...]`. |
| Cannot convert type 'null' to 'fun[i32 -> i32]' | `null` is used as a `fun` value. |
| Cannot use uninitialized values | A variable of a `fun` type is used before it is given a value. |
| 'fun[i32 -> i32]' has no null | A `fun` type is used where `T: null` is required. |
| No operation defined for '==' between 'fun[i32 -> i32]' and 'fun[i32 -> i32]' | Two `fun` values are compared. |
| Cannot pass 'fun[i32 -> i32]' values to variadic functions | A `fun` value is passed to a variadic function. |
| Cannot use 'fun[i32]' in 'ext' signatures | An `ext` signature has a `fun[...]`. |
| Cannot reassign functions | A declared function is assigned to. |
| Cannot convert type 'fun[i32 -> i32]' to 'ext fun[i32 -> i32]' | A `fun` value is used as an `ext fun`. |

## See also

- [Function types](../closures.md#function-types) and [`ext fun` types](../closures.md#ext-fun-types) in the guide
- [Lambdas](lambdas.md), [`fun`](fun.md), [`ext`](ext.md)
- [`dyn`](dyn.md), [Constraints](constraints.md)
