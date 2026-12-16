# `dyn`

`dyn[Trait]` is a value of some type that implements a trait, where the type is only known when the program runs; it's always reached through a pointer.

## Forms

```text
ptr[dyn[Trait]]
imm[dyn[Trait]]
imm[dyn[fun[Type -> Result]]]
```

## Rules

- A pointer to a `dyn[K]` holds two addresses, the value's and a table of its type's `K` members, so it takes 16 bytes, aligned to 8. Its default is `null`, and it can be copied.
- `dyn[K]` itself has no fixed size. It can't be stored, passed, returned, copied, put in an array, used as a type argument or measured with `sizeOf(dyn[K])`: "Cannot use 'dyn[Shape]' by value". `K` must be a trait, "'i32' is not a trait", or a [function type](function-types.md).
- A pointer to a value converts on its own to a pointer to a `dyn[K]` when the value's type implements `K`: a `ptr[T]` to a `ptr[dyn[K]]` or an `imm[dyn[K]]`, and an `imm[T]` to an `imm[dyn[K]]`. `imm[dyn[K]](p)` writes it out. A type that doesn't implement `K` doesn't convert, "Cannot convert type 'imm[Point]' to 'imm[dyn[Shape]]'", and neither does a value without `@`: "Cannot convert type 'Circle' to 'imm[dyn[Shape]]'".
- Calls through the pointer look up the member in the table. The trait's methods and properties work, default bodies included, and through an `imm` only those that don't change the value: "Cannot write through read-only pointers". Static functions can't be called, "Cannot use static functions through values", and neither can generic methods, members that take `own self` and members that use `Self` other than as the receiver: "Cannot call 'same' through 'dyn[Shape]'".
- When `K` requires another trait, as in `Shape: trait req Named`, its members are reachable too, and a pointer to a `dyn[Shape]` converts to one to a `dyn[Named]`. Not the other way: "Cannot convert type 'imm[dyn[Named]]' to 'imm[dyn[Shape]]'".
- `*p` is good only for calls, type tests and `drop *p`, which runs the value's destructor. `sizeOf(*p)` and `alignOf(*p)` read the value's size and alignment from the table at run time. The pointer has no arithmetic and no indexing: "Cannot index into type 'imm[dyn[Shape]]'".
- `*p is Circle` and `match *p` test which type the value has, and can bind it as that type. A `match` expression needs an `else` arm: "This match doesn't handle every value of 'dyn[Shape]'". A type that doesn't implement `K` can never match: "'Point' doesn't implement 'Shape'".
- `==` and `!=` compare the value's address, and compare with `null`. The pointer converts on its own to an untyped pointer, a `ptr[dyn[K]]` to `ptr` or `imm` and an `imm[dyn[K]]` to `imm`, but not to a pointer to a type: "Cannot convert type 'imm[dyn[Shape]]' to 'imm[Circle]'".
- A pointer to a `dyn` can't appear in an `ext` signature: "Cannot use 'dyn[Shape]' in 'ext' signatures".
- A declaration with a `K: trait` parameter can use `dyn[K]`. A `dyn` type isn't a constraint; a bound names the trait itself: "Cannot use 'dyn' types as constraints".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Shape: trait
{
	area: fun(self) -> f64
	scale: fun(mut self, factor: f64)
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => 3.0 * self.radius * self.radius
	scale: fun(mut self, factor: f64) => self.radius *= factor
}

Square: rec impl Shape
{
	side: f32

	area: fun(self) -> f64 => self.side * self.side
	scale: fun(mut self, factor: f64) => self.side *= f32(factor)
}

kind: fun(shape: imm[dyn[Shape]]) -> cstr => match *shape
{
	Circle(radius: > 1.0) => "big circle"
	Circle => "circle"
	else => "other"
}

main: fun
{
	var circle = Circle(1.0)
	val square = Square(2.0)
	val shapes: array[imm[dyn[Shape]], 2] = [@circle, @square]
	for shape in shapes
		printf("%s %.1f %zu\n", kind(shape), shape.area(), sizeOf(*shape))

	val grow: ptr[dyn[Shape]] = @circle
	grow.scale(2.0)
	printf("%s %.1f %zu\n", kind(grow), circle.radius, sizeOf(grow))
}
```

```output
circle 3.0 8
other 4.0 4
big circle 2.0 16
```

## See also

- [Trait objects](../trait-objects.md) in the guide
- [`trait`](trait.md), [`impl`](impl.md), [`ptr` and `imm`](ptr.md)
- [`is` and patterns](is.md), [Function types](function-types.md)
