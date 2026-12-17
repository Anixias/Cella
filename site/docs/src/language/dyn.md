# `dyn`

`dyn[Trait]` reaches a value of some type that implements a trait, where the type is only known when the program runs.

```celvi
~ mod example
~
~ use std.io.printLine
~
Shape: trait
{
	area: fun(self) -> f64
}

Square: rec impl Shape
{
	side: f64

	area: fun(self) -> f64 => self.side * self.side
}

describe: fun(shape: dyn[Shape]) => printLine("{shape.area()}")

main: fun
{
	val square = Square(3.0)
	describe(@square)
}
```

```output
9
```

## Syntax

```forms
dyn[Trait]
dyn[mut Trait]
dyn[fun[Type -> Result]]
```

## Representation

A `dyn[K]` holds two addresses, the value's and a table of its type's `K` members, so it takes 16 bytes, aligned to 8. `K` must be a trait or a [function type](function-types.md).

A trait object can be copied, stored, passed, returned, and put in arrays like any value. Its default is `null`. `==` and `!=` compare the value's address, and compare with `null`.

## Read-only and writable

`dyn[K]` only reads the value, like an `imm`. `dyn[mut K]` can also change it, like a `ptr`. [`ptr` and `imm`](ptr.md) describes both.

## Conversions

A pointer to a value converts on its own to a trait object when the value's type implements `K`. A value without `@` does not convert.

| From | Converts on its own to |
| --- | --- |
| `ptr[T]` | `dyn[mut K]` or `dyn[K]` |
| `imm[T]` | `dyn[K]` |
| `dyn[mut K]` | `dyn[K]`, `ptr`, or `imm` |
| `dyn[K]` | `imm` |
| `dyn[Shape]`, where `Shape: trait req Named` | `dyn[Named]` |

`dyn[K](p)` writes the conversion from a pointer out, and `dyn[mut K](d)` turns a `dyn[K]` back into one that writes. A `dyn[Named]` does not convert to a `dyn[Shape]`, and a trait object does not convert to a pointer to a type.

## Calls

A call looks up the member in the table. The trait's methods and properties work, default bodies included. Through a `dyn[K]`, only those that do not change the value work.

Static functions cannot be called through a trait object. Neither can generic methods, members that take `own self`, and members that use `Self` other than as the receiver.

When `K` requires another trait, the other trait's members are reachable too. A `dyn[fun[...]]` is called like a function, as in `f(x)`, and so is a `dyn[K]` whose trait requires a function type.

```celvi
~ mod example
~
~ use std.io.printLine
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

main: fun
{
	var circle = Circle(1.0)
	val shape: dyn[mut Shape] = @circle
	shape.scale(2.0)
	val view: dyn[Shape] = shape
	printLine("{circle.radius} {view.area()}")
}
```

```output
2 12
```

## The value behind it

`*shape` is the value itself, written `*dyn[Shape]` in messages. It is good only for calls, type tests, and `drop *shape`, which runs the value's destructor through a `dyn[mut K]`. It cannot be copied or stored.

`sizeOf(*shape)` and `alignOf(*shape)` read the value's size and alignment from the table at run time. A trait object has no arithmetic and no indexing.

## Type tests

`*shape is Circle` and `match *shape` test which type the value has, and can bind it as that type. A `match` expression needs an `else` arm. A type that does not implement `K` can never match.

```celvi
~ mod example
~
~ use std.io.printLine
~
Shape: trait
{
	area: fun(self) -> f64
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => 3.0 * self.radius * self.radius
}

Square: rec impl Shape
{
	side: f32

	area: fun(self) -> f64 => self.side * self.side
}

kind: fun(shape: dyn[Shape]) -> str => match *shape
{
	Circle(radius: > 1.0) => "big circle"
	Circle => "circle"
	else => "other"
}

main: fun
{
	val circle = Circle(2.0)
	val square = Square(2.0)
	val shapes: array[dyn[Shape], 2] = [@circle, @square]
	for shape in shapes
		printLine("{kind(shape)} {shape.area()} {sizeOf(*shape)}")
}
```

```output
big circle 12 8
other 4 4
```

## Generic code and C

A declaration with a `K: trait` parameter can use `dyn[K]`. A `dyn` type is not a constraint. A bound names the trait itself.

A trait object cannot appear in an `ext` signature.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'i32' is not a trait | `K` is neither a trait nor a function type. |
| Cannot convert type 'imm[Point]' to 'dyn[Shape]' | The value's type does not implement the trait. |
| Cannot convert type 'Circle' to 'dyn[Shape]' | A value is converted without `@`. |
| Cannot write through read-only pointers | A member that changes the value is called through a `dyn[K]`. |
| Cannot use static functions through values | A static function is called through a trait object. |
| Cannot call 'same' through 'dyn[Shape]' | A generic method, a member that takes `own self`, or a member that uses `Self` other than as the receiver is called through a trait object. |
| Cannot convert type 'dyn[Named]' to 'dyn[Shape]' | A trait object is converted to one for a trait that requires its own. |
| Cannot use '*dyn[Shape]' by value | The value behind a trait object is copied or stored. |
| Cannot index into type 'dyn[Shape]' | A trait object is indexed. |
| This match doesn't handle every value of '*dyn[Shape]' | A `match` expression on the value behind a trait object has no `else` arm. |
| 'Point' doesn't implement 'Shape' | A type test names a type that does not implement the trait. |
| Cannot convert type 'dyn[Shape]' to 'imm[Circle]' | A trait object is converted to a pointer to a type. |
| Cannot use 'dyn[Shape]' in 'ext' signatures | An `ext` signature has a trait object. |
| Cannot use 'dyn' types as constraints | A bound names a `dyn` type. |

## See also

- [Trait objects](../trait-objects.md) in the guide
- [`trait`](trait.md), [`impl`](impl.md), [`ptr` and `imm`](ptr.md)
- [`is` and patterns](is.md), [Function types](function-types.md)
