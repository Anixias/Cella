# `trait`

A trait names a set of members that several types can provide. Generic code can use those members on any type that implements the trait.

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

report[T: Shape]: fun(shape: T) => printLine("{shape.area():f1}")

main: fun
{
	report(Square(3.0))
}
```

```output
9.0
```

## Syntax

```forms
Name: trait
{
	method: fun(self, parameter: Type) -> Type
	function: fun(parameter: Type) -> Self
	property: get(self) -> Type
	operator: op(a: Self, b: Self) -> Type
	new: op(parameter: Type)
	constant: const Type
	constant: const Type = value
	member: fun(self) -> Type => body
	helper: pvt fun(self) -> Type => body
}

Name: trait req Trait + constraint { ... }
Name: trait req Trait
Name[T]: trait { ... }
Name: trait req
	for Name in list
		Trait[Name]
```

```forms
[T: Trait]
T.constant
Trait(value).member()
Trait(Type).function()
```

## Requirements and defaults

A trait's body lists its requirements, written like the members of a record without their bodies. They can be methods, static functions, properties, operators, constructors, [conversions](as.md), and constants. A trait cannot hold fields, static fields, or a destructor.

`Self` stands for the implementing type. It exists only inside traits.

A requirement with a body is a default, which a type gets unless it writes its own. A `pvt` member is a helper that only the trait's own bodies can use. It needs a body, and it is hidden everywhere else.

```celvi
~ mod example
~
~ use std.io.printLine
~
Shape: trait
{
	area: fun(self) -> f64
	name: fun(self) -> str => "shape"
	report: fun(self) => printLine("{self.name()}: {self.area():f1}")
}

Square: rec impl Shape
{
	side: f64

	area: fun(self) -> f64 => self.side * self.side
	name: fun(self) -> str => "square"
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => 3.14 * self.radius * self.radius
}

main: fun
{
	Square(2.0).report()
	Circle(1.0).report()
}
```

```output
square: 4.0
shape: 3.1
```

## Constants

A constant requirement such as `bits: const u32` needs a value from every implementation. `bytes: const u32 = bits / 8` is a default. An implementation's constant must have the requirement's type.

A constant is read through a type, as in `T.bits`, or by its bare name inside the trait and its implementations. It folds to a constant for each type.

```celvi
~ mod example
~
~ use std.io.printLine
~
Integer: trait
{
	bits: const u32
	bytes: const u32 = bits / 8
}

Word: rec impl Integer
{
	value: u16

	bits: const u32 = 16
}

describe[T: Integer]: fun => printLine("{T.bits} {T.bytes}")

main: fun
{
	describe[Word]()
}
```

```output
16 2
```

## Implementing and bounds

A type implements a trait only by saying so, as [`impl`](impl.md) describes. Members with the right names are not enough.

A bound `[T: Trait]` gives generic code every member of the trait. That covers methods and properties on values, static functions and constants on `T`, operators, and constructors as `T(...)`.

## Required traits

`req` lists what every implementing type must also have: other traits, and [constraints](constraints.md) such as `copy` or `new(i32)`, joined with `+`. A trait with nothing of its own to require needs no body. A trait cannot require itself.

Implementing a trait implements the traits it requires too, in the same declaration or block. Requirements chain. A bound on the trait meets bounds on the traits it requires.

A trait that requires another can declare one of that trait's members again, with the same signature and a body. That body is the default for the required trait's member everywhere it is used. When several traits on the way give one, the one from the trait that requires the others wins. Two defaults from unrelated traits are an error.

`req` before `fun` or `op` in such a declaration removes the default instead.

A `for` or `if` in the list adds a requirement for each item of a [description's list](../type-metadata.md#generated-requirements), on the next line or between braces.

```celvi
~ mod example
~
~ use std.io.printLine
~
Eq: trait
{
	==: op(a: Self, b: Self) -> bool
}

Sized: trait req Eq
{
	size: fun(self) -> i32

	==: op(a: Self, b: Self) -> bool => a.size() == b.size()
}

Box: rec impl Sized
{
	width: i32

	size: fun(self) -> i32 => self.width
}

same[T: Eq]: fun(a: T, b: T) -> bool => a == b

main: fun
{
	printLine("{same(Box(3), Box(3))} {Box(1) == Box(2)}")
}
```

```output
true false
```

## Members with the same name

When a type has members of the same name from two traits, a call by that name is ambiguous. `Area(s).size()` calls `Area`'s method, and `Area(Square).unit()` calls its static function. A trait on its own is not a value.

## Generic traits and `dyn`

A trait can take type parameters, whose defaults can use `Self`, as in `Combine[Rhs = Self]: trait`.

A `K: trait` parameter takes a trait instead of a type, as [Constraints](constraints.md) describes. `dyn[Trait]` reaches a value of any type that implements the trait, chosen at run time, as [`dyn`](dyn.md) describes.

## Diagnostics

| Message | Cause |
| --- | --- |
| Type 'Self' not found in this scope | `Self` is used outside a trait. |
| Cannot declare fields in traits | A trait declares a field. |
| Cannot declare static fields in traits | A trait declares a static field. |
| Cannot declare destructors in traits | A trait declares a destructor. |
| 'pvt' members need a body | A `pvt` member of a trait has no body. |
| 'mark' is private to its trait | A `pvt` trait member is used outside the trait's own bodies. |
| 'bits' doesn't match 'Integer.bits' | An implementation's constant does not have the requirement's type. |
| 'report' requires 'T: Shape' | A type argument does not implement the trait its bound names. |
| 'Bounded' requires 'Self: copy' | An implementing type misses a constraint the trait requires. |
| 'Even' requires itself | A trait requires itself. |
| 'Eq.==' has defaults in both 'Ranked' and 'Sized' | Two unrelated traits give a default for the same member. |
| 'Point' needs 'Eq.!=' | An implementing type does not declare a required member that has no default. |
| Call to 'size' is ambiguous | A member is called by a name that two traits give the type. |
| Cannot use traits as values | A trait is used where a value is expected. |

## See also

- [Traits](../traits.md) in the guide
- [`impl`](impl.md), [Constraints](constraints.md), [`dyn`](dyn.md)
- [Trait objects](../trait-objects.md), [Constant traits](../constant-functions.md#constant-traits)
