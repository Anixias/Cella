# Function types

A function type, `fun[Parameters -> Result]`, holds a function that takes those parameter types and returns that result.

## Forms

```text
fun[Type, Type -> Result]
fun[Type]
fun[-> Result]
fun[]
```

C function pointers:

```text
ext fun[Type, Type -> Result]
ext fun[Type, ... -> Result]
```

Any function or closure with a signature, behind a pointer:

```text
imm[dyn[fun[Type -> Result]]]
```

## Rules

- A function's name without a call is a value of its function type, and so is a [lambda](lambdas.md) that captures nothing. Function values can be stored in variables, fields, arrays and module variables, passed and returned, and are called like functions. An overloaded name stands for the overload whose type is expected.
- The parameter types and the result must match exactly, pointers included: "Cannot convert type 'fun[imm[i32]]' to 'fun[ptr[i32]]'".
- A `fun[...]` takes 16 bytes, aligned to 8, and holds code only. A lambda with captures has a type of its own, so it doesn't fit one: "Cannot convert a lambda with captures to 'fun[-> i32]'". A parameter takes closures with a constraint, `F: fun[i32 -> i32]`, or as a pointer to a `dyn[fun[i32 -> i32]]`.
- A `fun` value always holds a function, so it can't be `null`, "Cannot convert type 'null' to 'fun[i32 -> i32]'", and has no default, since all zero bytes isn't a function. A variable of a `fun` type must be given a value before it's used, "Cannot use uninitialized values", and `fun` types meet neither `T: default` nor `T: null`: "'fun[i32 -> i32]' has no null".
- Function values can be copied, but not compared: "No operation defined for '==' between 'fun[i32 -> i32]' and 'fun[i32 -> i32]'". A `fun[...]` can't be passed to a variadic function, "Cannot pass 'fun[i32 -> i32]' values to variadic functions", or appear in an `ext` signature: "Cannot use 'fun[i32]' in 'ext' signatures".
- A declared function can't be assigned to: "Cannot reassign functions".
- `ext fun[...]` is a C function pointer: the address of a function that uses C's calling convention, 8 bytes, aligned to 8. Functions declared with `ext fun`, functions from `ext` blocks, any other function named directly and lambdas that capture nothing give one. It's the type for callbacks that C calls, and `...` makes it a variadic C function.
- An `ext fun` value converts to the `fun` type with the same signature, but a `fun` value never becomes an `ext fun`: "Cannot convert type 'fun[i32 -> i32]' to 'ext fun[i32 -> i32]'". Unlike a `fun`, it's a C function pointer, so it can be `null`: `null` converts to it, `==` and `!=` compare it with `null` or with another `ext fun` of its type, a variable declared without a value starts as `null`, and `ext fun` types meet `T: null` and `T: default`. Calling a null one crashes.
- `dyn[fun[...]]` is a [trait object](dyn.md) for any function or closure with that signature, reached through a pointer of 16 bytes. A call through the pointer needs the `*`, as in `(*f)(x)`.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
ext
{
	qsort: fun(base: ptr, count: usize, size: usize, compare: ext fun[imm, imm -> i32])
	abs: fun(value: i32) -> i32
}

double: fun(x: i32) -> i32 => x * 2

compare: ext fun(a: imm, b: imm) -> i32 => *imm[i32](a) - *imm[i32](b)

apply: fun(f: fun[i32 -> i32], x: i32) -> i32 => f(x)

main: fun
{
	val handlers: array[fun[i32 -> i32], 3] = [double, abs, fun(x) => x + 1]
	for handler in handlers
		printf("%d ", apply(handler, -5))

	var values = [30, 10, 20]
	qsort(@values, values.length, sizeOf(i32), compare)
	printf("%d %d %d\n", values[0], values[1], values[2])

	val offset = 100
	val shift = fun(x: i32) -> i32 => x + offset
	val any: imm[dyn[fun[i32 -> i32]]] = @shift
	printf("%d %zu %zu\n", (*any)(1), sizeOf(fun[i32 -> i32]), sizeOf(ext fun[i32 -> i32]))
}
```

```output
-10 5 -4 10 20 30
101 16 8
```

## See also

- [Function types](../closures.md#function-types) and [`ext fun` types](../closures.md#ext-fun-types) in the guide
- [Lambdas](lambdas.md), [`fun`](fun.md), [`ext`](ext.md)
- [`dyn`](dyn.md), [Constraints](constraints.md)
