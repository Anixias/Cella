# Lambdas

A lambda is a function without a name, written in the middle of an expression; one that uses the variables around it is a closure.

## Forms

```text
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

## Rules

- A lambda without parameters leaves out the parentheses. `fun() => ...` gets the hint "Redundant '()'".
- An expression body's value is the result. A block body returns with `ret`, which leaves the lambda, not the function around it.
- Where a function type is expected, as a parameter's type, a variable's declared type or a type parameter's constraint, the lambda takes its parameter types and result type from it. Types written in the lambda must match:
  - too many or too few parameters: "'fun[i32 -> i32]' takes one parameter";
  - other parameter types: the lambda keeps its own type, which returns nothing without `-> Type`, as in "Cannot convert type 'fun[i64]' to 'fun[i32 -> i32]'".
- A lambda stored in a local without a type takes its parameter types from the lambda or from the local's later uses: "Cannot infer the type of 'x'". Without `-> Type` it returns nothing, so a value as its body is "Cannot use values as statements".
- In a call to a generic function, a lambda with an expression body can settle a type parameter through its result. A block body can't: "Cannot infer the return type".
- A lambda captures the local variables and parameters it uses, by value, when it's made. A later change to the variable doesn't reach the lambda.
- A captured value that copies is copied. One that can't be copied moves into the lambda, so the function can't use it afterwards, and it's destroyed with the lambda. The lambda can't move it out: "Cannot move captured variables".
- A captured `var` or parameter can be changed inside. The change stays in the lambda's copy and lasts from one call to the next. When the function goes on to use its own variable: "Cannot write captured copies of locals used later". A captured `val` can't be changed: "Cannot reassign values".
- To change a variable outside, capture a pointer to it. The compiler doesn't check that the variable outlives the lambda.
- A lambda that uses `self` captures a copy of the value, so `self`'s type must copy: "Cannot copy 'File'".
- A lambda copies when everything it captured copies, and the copy has captured values of its own. Otherwise it moves.
- A lambda without captures is a function value, of type `fun[...]`, and fits any function type with its signature.
- A lambda with captures has a type of its own, the size of what it captured, which has no name. It doesn't fit a `fun[...]`: "Cannot convert a lambda with captures to 'fun[-> i32]'". Two of them never share a type: "Cannot convert between different lambdas".
- A parameter `f: F` with `[F: fun[A -> R]]` takes anything that can be called that way: a function, an `ext fun` or a lambda. The call goes straight to its code. A generic record keeps one in a field of type `F`.
- `dyn[fun[A -> R]]` is a trait object for any function or lambda with that signature, so pointers to lambdas of different types share the type `imm[dyn[fun[A -> R]]]`. A call through one is written `(*f)(x)`. To own a lambda of any type, as when returning one, keep it in a box such as the standard library's [`DynBox`](celvi-std:std/mem/DynBox).
- A function's name without a call is a value of its function type. For an overloaded name, the expected type picks the overload: "Reference to 'half' is ambiguous" when nothing decides, "No overload of 'half' matches 'fun[i32 -> i64]'" when none fits.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
twice[F: fun[i32 -> i32]]: fun(f: F, x: i32) -> i32 => f(f(x))

apply: fun(f: fun[i32 -> i32], x: i32) -> i32 => f(x)

double: fun(x: i32) -> i32 => x * 2

main: fun
{
	var step = 3
	val add = fun(x: i32) -> i32 => x + step
	step = 100
	printf("%d %d %d\n", twice(add, 1), twice(double, 1), apply(fun(x) => x - 1, 5))

	var count = 0
	val next = fun -> i32
	{
		count += 1
		ret count
	}

	next()
	printf("%d\n", next())

	val show = fun(x: i32) { printf("show %d\n", x) }
	val scaled = fun(x: i32) { printf("scaled %d\n", x * step) }
	val handlers: array[imm[dyn[fun[i32]]], 2] = [@show, @scaled]
	for handler in handlers
		(*handler)(2)
}
```

```output
7 4 4
2
show 2
scaled 200
```

## See also

- [Lambdas](../closures.md#lambdas) and [Captures](../closures.md#captures) in the guide
- [Taking a callback](../closures.md#taking-a-callback) in the guide
- [Function types](function-types.md), [`dyn`](dyn.md), [`fun`](fun.md), [`ret`](ret.md)
