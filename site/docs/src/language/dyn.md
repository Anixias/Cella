# `dyn`

`dyn[Trait]` reaches a value of some type that implements a trait, where the type is only known when the program runs.

## Forms

```forms
dyn[Trait]
dyn[mut Trait]
dyn[fun[Type -> Result]]
```

## Rules

- A `dyn[K]` holds two addresses, the value's and a table of its type's `K` members, so it takes 16 bytes, aligned to 8. Its default is `null`, and it can be copied, stored, passed, returned and put in arrays like any value. `K` must be a trait, "'i32' is not a trait", or a [function type](function-types.md).
- `dyn[K]` only reads the value, like an `imm`, and `dyn[mut K]` can also change it, like a `ptr` ([`ptr` and `imm`](ptr.md)). A `dyn[mut K]` converts on its own to a `dyn[K]`, and `dyn[mut K](d)` turns a `dyn[K]` back into one that writes.
- A pointer to a value converts on its own to a trait object when the value's type implements `K`: a `ptr[T]` to a `dyn[mut K]` or a `dyn[K]`, and an `imm[T]` to a `dyn[K]`. `dyn[K](p)` writes it out. A type that doesn't implement `K` doesn't convert, "Cannot convert type 'imm[Point]' to 'dyn[Shape]'", and neither does a value without `@`: "Cannot convert type 'Circle' to 'dyn[Shape]'".
- Calls look up the member in the table. The trait's methods and properties work, default bodies included, and through a `dyn[K]` only those that don't change the value: "Cannot write through read-only pointers". Static functions can't be called, "Cannot use static functions through values", and neither can generic methods, members that take `own self` and members that use `Self` other than as the receiver: "Cannot call 'same' through 'dyn[Shape]'". A `dyn[fun[...]]` is called like a function, as in `f(x)`, and so is a `dyn[K]` whose trait requires a function type.
- When `K` requires another trait, as in `Shape: trait req Named`, its members are reachable too, and a `dyn[Shape]` converts to a `dyn[Named]`. Not the other way: "Cannot convert type 'dyn[Named]' to 'dyn[Shape]'".
- `*shape` is the value itself, written `*dyn[Shape]` in messages. It's good only for calls, type tests and `drop *shape`, which runs the value's destructor through a `dyn[mut K]`. It can't be copied or stored: "Cannot use '*dyn[Shape]' by value". `sizeOf(*shape)` and `alignOf(*shape)` read the value's size and alignment from the table at run time. A trait object has no arithmetic and no indexing: "Cannot index into type 'dyn[Shape]'".
- `*shape is Circle` and `match *shape` test which type the value has, and can bind it as that type. A `match` expression needs an `else` arm: "This match doesn't handle every value of '*dyn[Shape]'". A type that doesn't implement `K` can never match: "'Point' doesn't implement 'Shape'".
- `==` and `!=` compare the value's address, and compare with `null`. A trait object converts on its own to an untyped pointer, a `dyn[mut K]` to `ptr` or `imm` and a `dyn[K]` to `imm`, but not to a pointer to a type: "Cannot convert type 'dyn[Shape]' to 'imm[Circle]'".
- A trait object can't appear in an `ext` signature: "Cannot use 'dyn[Shape]' in 'ext' signatures".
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

kind: fun(shape: dyn[Shape]) -> cstr => match *shape
{
	Circle(radius: > 1.0) => "big circle"
	Circle => "circle"
	else => "other"
}

main: fun
{
	var circle = Circle(1.0)
	val square = Square(2.0)
	val shapes: array[dyn[Shape], 2] = [@circle, @square]
	for shape in shapes
		printf("%s %.1f %zu\n", kind(shape), shape.area(), sizeOf(*shape))

	val grow: dyn[mut Shape] = @circle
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
