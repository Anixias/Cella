# Function values and closures

Functions are values in Celvi: they can be stored in variables and fields, passed to other functions and returned from them. A *lambda* writes a function in the middle of an expression, and a lambda that uses the variables around it is a *closure*.

## Function types

A function type lists the parameter types and the result type between brackets, with `->` before the result:

| Type | A function that |
| --- | --- |
| `fun[i32, i32 -> i32]` | takes two `i32`s and returns an `i32` |
| `fun[str]` | takes a `str` and returns nothing |
| `fun[-> bool]` | takes nothing and returns a `bool` |
| `fun[]` | takes nothing and returns nothing |

The parameters can be pointers, as in any function: `fun[ptr[i32], i32]` takes a pointer it can write through and an `i32`, and `fun[imm[Text] -> i32]` reads a `Text` through a pointer (see [Pointers](pointers.md)).

## Functions as values

A function's name, without a call, is a value of its function type:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
double: fun(x: i32) -> i32 => x * 2
triple: fun(x: i32) -> i32 => x * 3

apply: fun(f: fun[i32 -> i32], x: i32) -> i32 => f(x)

pick: fun(big: bool) -> fun[i32 -> i32]
{
	if big
		ret triple

	ret double
}

main: fun
{
	var f = double
	printf("%d %d\n", f(5), apply(triple, 5))
	f = pick(true)
	printf("%d %d\n", f(5), pick(false)(7))

	val table = [double, triple]
	for g in table
		printf("%d ", g(10))

	printf("\n")
}
```

```output
10 15
15 14
20 30 
```

`var f = double` gives `f` the type `fun[i32 -> i32]`. Calling a function value looks like calling a function. Function values go anywhere other values do, such as arrays, record fields and module variables:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Handler: rec
{
	name: cstr
	run: fun[i32 -> i32]
}

negate: fun(x: i32) -> i32 => -x

current: var fun[i32 -> i32] = negate

main: fun
{
	val handler = Handler("negate", negate)
	printf("%s %d %d\n", handler.name, handler.run(4), current(5))
	printf("%zu\n", sizeOf(fun[i32 -> i32]))
}
```

```output
negate -4 -5
16
```

`handler.run(4)` calls the function stored in the field. A value of type `fun[...]` stands for code only, and it's 16 bytes. A closure, which also carries data, has a type of its own, as [Captures](#captures) explains.

A function value always holds a function, so it can't be `null`. Function values also can't be compared, can't be passed to C's variadic functions, and a declared function can't be assigned to:

```celvi error
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
double: fun(x: i32) -> i32 => x * 2

main: fun
{
	var f: fun[i32 -> i32] = null
	val same = double == double
	printf("%d\n", double)
	double = double
}
```

```errors
Cannot convert type 'null' to 'fun[i32 -> i32]'
No operation defined for '==' between 'fun[i32 -> i32]' and 'fun[i32 -> i32]'
Cannot pass 'fun[i32 -> i32]' values to variadic functions
Cannot reassign functions
```

### Overloaded functions

The name of an overloaded function stands for the overload whose type is expected. A local without a type waits for its uses to decide (see [Variables and constants](variables.md)):

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
half: fun(x: i32) -> i32 => x / 2
half: fun(x: f64) -> f64 => x / 2.0

apply: fun(f: fun[i32 -> i32], x: i32) -> i32 => f(x)

main: fun
{
	val exact: fun[f64 -> f64] = half
	val g = half
	printf("%.1f %d %d\n", exact(5.0), apply(half, 9), apply(g, 7))
}
```

```output
2.5 4 3
```

When nothing settles it, or no overload has the expected type, the name is an error:

```celvi error
~ mod example
~
half: fun(x: i32) -> i32 => x / 2
half: fun(x: f64) -> f64 => x / 2.0

main: fun
{
	val g = half
	val wide: fun[i32 -> i64] = half
}
```

```errors
Reference to 'half' is ambiguous
No overload of 'half' matches 'fun[i32 -> i64]'
```

### Pointers in function types

A function that takes pointers is called through a function value with `@`, as it is directly:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
damage: fun(hp: ptr[i32], amount: i32)
{
	*hp -= amount
}

apply: fun(action: fun[ptr[i32], i32], target: ptr[i32])
{
	action(target, 4)
}

main: fun
{
	var hp = 20
	val hurt = damage
	hurt(@hp, 3)
	apply(damage, @hp)
	printf("%d\n", hp)
}
```

```output
13
```

The parameter types are part of the type and must match exactly: `damage` is a `fun[ptr[i32], i32]`, and it doesn't fit a `fun[i32, i32]` or a `fun[imm[i32], i32]`.

## `ext fun` types

`ext fun[A -> R]` is a C function pointer: the address of a function that uses C's calling convention, 8 bytes, with no captured data. It's the type for callbacks that C code calls, like `qsort`'s comparison, and `ext fun[cstr, ... -> i32]` points to a variadic C function such as `printf`. A function declared with `ext fun`, a function from an `ext` block, any Celvi function named directly and a lambda that captures nothing all give `ext fun` values:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ 	abs: fun(value: i32) -> i32
~ }
~
twice: ext fun(x: i32) -> i32 => x * 2
double: fun(x: i32) -> i32 => x * 2

applyExt: fun(f: ext fun[i32 -> i32], x: i32) -> i32 => f(x)
applyFun: fun(f: fun[i32 -> i32], x: i32) -> i32 => f(x)

main: fun
{
	val native: ext fun[i32 -> i32] = double
	printf("%d %d %d\n", applyExt(twice, 3), applyExt(abs, -4), native(5))
	printf("%d %d\n", applyFun(twice, 6), applyFun(abs, -7))
	printf("%zu\n", sizeOf(ext fun[i32 -> i32]))
}
```

```output
6 4 10
12 7
8
```

An `ext fun` value converts to the matching `fun` type, as `applyFun(abs, -7)` shows. The other way, a `fun` value can't become an `ext fun`, since C would call it the wrong way:

```celvi error
~ mod example
~
double: fun(x: i32) -> i32 => x * 2

main: fun
{
	val f = double
	val native: ext fun[i32 -> i32] = f
}
```

```errors
Cannot convert type 'fun[i32 -> i32]' to 'ext fun[i32 -> i32]'
```

[Calling C](calling-c.md) covers callbacks in C APIs.

## Lambdas

A lambda is a function without a name, written where it's used: `fun`, the parameters, and then `=>` and an expression or a block:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
apply: fun(f: fun[i32 -> i32], x: i32) -> i32 => f(x)

call: fun(f: fun[-> i32]) -> i32 => f()

run: fun(f: fun[]) => f()

main: fun
{
	printf("%d %d\n", apply(fun(x) => x * 2, 5), apply(fun(x) { ret x * x }, 5))
	printf("%d %d\n", call(fun => 42), call(fun { ret 43 }))
	run(fun { printf("ran\n") })
	run(fun => printf("ran again\n"))
}
```

```output
10 25
42 43
ran
ran again
```

A lambda with no parameters leaves out the parentheses: `fun => 42`, `fun { ... }`. A block body returns with `ret`, like a function's.

### Types come from the expected function type

A lambda passed where a function type is expected, or stored in a variable of a function type, takes its parameter types and its result type from that type. They can also be written out, as long as they match:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
bumpAll: fun(values: ptr[array[i32, 3]], bump: fun[ptr[i32]])
{
	for @value in *values
		bump(value)
}

main: fun
{
	var values = [3, 1, 2]
	bumpAll(@values, fun(value) { *value += 10 })
	bumpAll(@values, fun(value: ptr[i32]) { *value *= 2 })
	printf("%d %d %d\n", values[0], values[1], values[2])

	val triple: fun[i32 -> i32] = fun(x) => x * 3
	val add: fun[i32, i32 -> i32] = fun(a: i32, b: i32) -> i32 => a + b
	printf("%d %d\n", triple(4), add(2, 3))
}
```

```output
26 22 24
12 5
```

In the first call, `value` is a `ptr[i32]` because `bump` is a `fun[ptr[i32]]`, so `*value += 10` changes the array's element.

A lambda that doesn't fit the expected type is an error:

```celvi error
~ mod example
~
apply: fun(f: fun[i32 -> i32], x: i32) -> i32 => f(x)

main: fun
{
	apply(fun(a, b) => a, 1)
	apply(fun(x: i64) => x, 1)
	apply(fun(x) => x > 0, 1)
}
```

```errors
'fun[i32 -> i32]' takes one parameter
Cannot convert type 'fun[i64]' to 'fun[i32 -> i32]'
Cannot convert type 'bool' to 'i32'
```

A lambda whose written parameter types don't match keeps its own type, and without `-> R` that type returns nothing, so the second error calls it a `fun[i64]`.

### Lambdas without an expected type

A lambda stored in a local without a type has nothing to learn its types from, other than the local's later uses. Its parameters take their types from those uses or from the lambda itself, and without `-> R` it returns nothing:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
apply: fun(f: fun[i32 -> i32], x: i32) -> i32 => f(x)

main: fun
{
	val square = fun(x: i32) -> i32 => x * x
	val greet = fun(name: cstr) => printf("hi %s\n", name)
	val triple = fun(x) => x * 3
	greet("there")
	printf("%d %d\n", square(5), apply(triple, 2))
}
```

```output
hi there
25 6
```

`triple` gets its type from `apply`, the one place it's used. When nothing gives a parameter its type, or a lambda without `-> R` has a value as its body, that's an error:

```celvi error
~ mod example
~
loose: fun
{
	val identity = fun(x) => x
}

valued: fun
{
	val add = fun(x: i32) => x + 1
}

main: fun
{
}
```

```errors
Cannot infer the type of 'x'
Cannot use values as statements
```

### Lambdas and generic functions

In a call to a generic function, the other arguments settle the type parameters first, and a lambda with an expression body supplies the rest from what it returns:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
transform[T: copy, U]: fun(value: T, f: fun[T -> U]) -> U => f(value)

main: fun
{
	val next = transform(20, fun(x) => x + 1)
	val half = transform(3, fun(x) => f64(x) / 2.0)
	val wide = transform(3, fun(x) -> i64 => x)
	printf("%d %.1f %lld\n", next, half, wide)
}
```

```output
21 1.5 3
```

A block body's result isn't used for inference, so it needs `-> R`:

```celvi error
~ mod example
~
transform[T: copy, U]: fun(value: T, f: fun[T -> U]) -> U => f(value)

main: fun
{
	val r = transform(2, fun(x) { ret x * 2 })
}
```

```errors
Cannot infer the return type
```

## Captures

A lambda can use the local variables and parameters of the function around it. It *captures* them, which makes it a closure:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
apply[F: fun[i32 -> i32]]: fun(f: F, x: i32) -> i32 => f(x)

main: fun
{
	var scale = 2
	val scaled = fun(x: i32) -> i32 => x * scale
	scale = 100
	printf("%d %d\n", scaled(5), apply(fun(x) => x + scale, 1))
}
```

```output
10 101
```

A closure captures by value: it holds its own copy of each variable, taken when the closure is made. `scaled` got its `scale` while it was 2, so the later assignment doesn't change what it does. `apply` takes its callback as a type parameter, `F: fun[i32 -> i32]`; [Taking a callback](#taking-a-callback) explains why.

The captured copies belong to the closure, and they last from one call to the next. A captured `var` or parameter can be changed inside, so a closure can keep count:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	var count = 0
	val next = fun -> i32
	{
		count += 1
		ret count
	}

	next()
	next()
	printf("%d\n", next())
}
```

```output
3
```

Inside the lambda, `count` is the closure's own copy, and `main`'s `count` is still 0. Since that's easy to get wrong, the compiler rejects it when the function goes on to use its own variable afterwards. A captured `val` can't be changed at all:

```celvi error
~ mod example
~
~ run[F: fun[]]: fun(f: F) => f()
~
main: fun
{
	var total = 0
	run(fun { total += 1 })
	val kept = total
	val base = 10
	run(fun { base = 5 })
}
```

```errors
Cannot write captured copies of locals used later
Cannot reassign values
```

### Changing a variable outside

To let a closure change a variable of the function around it, capture a pointer to the variable. The copy of the pointer still points to the same place:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
each[F: fun[i32]]: fun(values: array[i32, 3], visit: F)
{
	for value in values
		visit(value)
}

main: fun
{
	var total = 0
	val sum = @total
	each([1, 2, 3], fun(value) { *sum += value })
	printf("%d\n", total)
}
```

```output
6
```

The closure is then only good as long as `total` is, like any [pointer](pointers.md#what-isnt-checked), and the compiler doesn't check that. A closure that captures only values has nothing to outlive.

### Captures that can't be copied

A variable whose type can't be copied moves into the closure. The function can't use it afterwards, and it's destroyed with the closure:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Texture: own rec
{
	id: i32

	drop: op
	{
		printf("free texture %d\n", self.id)
	}
}

main: fun
{
	val grass = Texture(7)
	val show = fun { printf("texture %d\n", grass.id) }
	show()
	val moved = show
	moved()
	printf("end\n")
}
```

```output
texture 7
texture 7
end
free texture 7
```

A closure can be copied when everything it captured can, and the copy has captured values of its own. Otherwise it moves, as `show` moves into `moved` here. The closure may be called again, so a lambda can't move a captured value out:

```celvi error
~ mod example
~
~ run[F: fun[]]: fun(f: F) => f()
~
Texture: own rec
{
	id: i32

	drop: op
	{
	}
}

consume: fun(texture: Texture)
{
}

main: fun
{
	val grass = Texture(1)
	run(fun { consume(grass) })
	val stone = Texture(2)
	val show = fun -> i32 => stone.id
	val id = stone.id
}
```

```errors
Cannot move captured variables
Cannot use moved values
```

To read such a value without giving it up, capture a pointer to it, as with `total` above.

### Closures in loops

Each pass of a loop has its own variables, and a closure made in one copies them, so closures from different passes don't affect each other:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
call[F: fun[-> i32]]: fun(f: F) -> i32 => f()

main: fun
{
	var total = 0
	for v in [10, 20, 30]
	{
		val get = fun -> i32 => v
		total += get() + call(fun => v)
	}

	printf("%d\n", total)
}
```

```output
120
```

## Taking a callback

A lambda that captures nothing is plain code, and fits any `fun[...]` with its signature. A closure also holds data, and every closure has a type of its own, with the size its captures need. So a closure doesn't fit a `fun[...]`, and two closures never have the same type:

```celvi error
~ mod example
~
call: fun(f: fun[-> i32]) -> i32 => f()

main: fun
{
	val base = 1
	call(fun => base)
	var pick = fun -> i32 => base
	pick = fun -> i32 => base + 1
}
```

```errors
Cannot convert a lambda with captures to 'fun[-> i32]'
Cannot convert between different lambdas
```

There are three ways to take a callback. Which one fits depends on what it must accept:

| The parameter | Accepts | The call costs |
| --- | --- | --- |
| `f: F`, with `F: fun[i32 -> i32]` | anything that can be called that way | nothing extra |
| `f: fun[i32 -> i32]` | functions, and lambdas without captures | a call through an address |
| `f: imm[dyn[fun[i32 -> i32]]]` | a pointer to anything that can be called that way | a call through a table |

### A function type as a constraint

`[F: fun[i32 -> i32]]` accepts any value that can be called that way: a function, an `ext fun`, or a closure. The generic function is compiled for each one, so the call goes straight to the code. This is the usual way to take a callback. Generic code can also keep the value in a field:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ ext
~ {
~ 	abs: fun(x: i32) -> i32
~ }
~
twice[F: fun[i32 -> i32]]: fun(f: F, x: i32) -> i32 => f(f(x))

Counter[F: fun[-> i32]]: rec
{
	next: F

	take: fun(self) -> i32 => self.next() * 10
}

double: fun(x: i32) -> i32 => x * 2

main: fun
{
	val step = 3
	printf("%d %d %d\n", twice(double, 1), twice(abs, -5), twice(fun(x) => x + step, 1))

	var count = 0
	val counter = Counter(fun -> i32
	{
		count += 1
		ret count
	})

	counter.next()
	printf("%d %d\n", counter.next(), counter.take())
}
```

```output
4 5 7
2 30
```

`Counter` holds a closure without naming its type, which is how a record keeps one. Calling a closure never needs a value that can change, even when it changes what it captured, so `take` can use a plain `self`.

A function that passes its callback on to more than one other function needs it to be copyable, as in `[F: copy + fun[i32 -> i32]]`, or takes a pointer to it, as in `f: imm[F]`, and calls it as `(*f)(x)`. [Generics](generics.md) covers constraints in general.

A value that doesn't fit the function type is an error at the call:

```celvi error
~ mod example
~
twice[F: fun[i32 -> i32]]: fun(f: F, x: i32) -> i32 => f(f(x))

main: fun
{
	twice(5, 1)
	twice(fun(a, b) => a, 1)
}
```

```errors
'twice' requires 'F: fun[i32 -> i32]'
'fun[i32 -> i32]' takes one parameter
```

### Closures of different types together

A function type also works as a trait, so `dyn[fun[i32]]` is a [trait object](trait-objects.md) for any function or closure with that signature. Pointers to it all have one type, whatever they point to, so closures of different types fit in one array, or in a variable that changes:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	var sum = 0
	val target = @sum
	val add = fun(x: i32) { *target += x }
	val show = fun(x: i32) { printf("got %d\n", x) }
	val handlers: array[imm[dyn[fun[i32]]], 2] = [@add, @show]
	for handler in handlers
		(*handler)(5)

	printf("%d\n", sum)
}
```

```output
got 5
5
```

A call through a pointer needs the `*`, as in `(*handler)(5)`. The pointers don't own the closures, so `add` and `show` must live as long as `handlers` is used.

## Calling through `*`

A call looks through a type's dereference operator (see [Operators](operators.md)). When `*v` gives a function, `v(...)` calls it, the same as `(*v)(...)`:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Logged: rec
{
	callback: fun[i32 -> i32]

	*: op(self) -> imm[fun[i32 -> i32]]
	{
		printf("call ")
		ret @self.callback
	}
}

double: fun(x: i32) -> i32 => x * 2

main: fun
{
	val f = Logged(double)
	printf("%d\n", f(5))
	printf("%d\n", (*f)(6))
}
```

```output
call 10
call 12
```

This is how a box type that owns a closure on the heap is called like the closure itself. Since a closure's type has no name, a function can't return a closure on its own. It can return a box that owns one, and the box keeps the closure and everything it captured alive:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ 	malloc: fun(size: usize) -> ptr
~ 	free: fun(memory: ptr)
~ }
~
Boxed[K: trait]: own rec
{
	object: pvt ptr[dyn[K]]

	of[T: K]: fun(value: T) -> Boxed[K]
	{
		val memory = ptr[T](malloc(sizeOf(T)))
		own *memory = value
		ret Boxed[K](memory)
	}

	*: op(self) -> imm[dyn[K]] => self.object

	drop: op
	{
		drop *self.object
		free(self.object)
	}
}

makeCounter: fun(start: i32) -> Boxed[fun[-> i32]]
{
	var count = start
	ret Boxed[fun[-> i32]].of(fun -> i32
	{
		count += 1
		ret count
	})
}

main: fun
{
	val next = makeCounter(10)
	next()
	val second = next()
	printf("%d %d\n", second, next())
}
```

```output
12 13
```

`Boxed.of` moves the closure into memory from `malloc`, and the destructor destroys it there and frees the memory. [Trait objects](trait-objects.md#owning-a-trait-object) explains the box.
