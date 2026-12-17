# `trait`

A trait names a set of members that several types can provide, so that generic code can use them on any type that implements it.

## Forms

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
```

```forms
[T: Trait]
T.constant
Trait(value).member()
Trait(Type).function()
```

## Rules

- A trait's body lists its requirements, written like the members of a record without their bodies: methods, static functions, properties, operators, constructors, [conversions](as.md) and constants. `Self` stands for the implementing type and exists only inside traits: "Type 'Self' not found in this scope".
- A trait can't hold fields, static fields or a destructor: "Cannot declare fields in traits", "Cannot declare static fields in traits", "Cannot declare destructors in traits".
- A requirement with a body is a default, which a type gets unless it writes its own. A `pvt` member is a helper that only the trait's own bodies can use. It needs a body, "'pvt' members need a body", and elsewhere it's hidden: "'mark' is private to its trait".
- A constant requirement, `bits: const u32`, needs a value from every implementation, and `bytes: const u32 = bits / 8` is a default. An implementation's constant must have the requirement's type: "'bits' doesn't match 'Integer.bits'". A constant is read through a type, as in `T.bits`, or by its bare name inside the trait and its implementations, and folds to a constant for each type.
- A type implements a trait only by saying so, as [`impl`](impl.md) describes. Members with the right names aren't enough: "'report' requires 'T: Shape'".
- A bound `[T: Trait]` gives generic code every member of the trait: methods and properties on values, static functions and constants on `T`, operators, and constructors as `T(...)`.
- `req` lists what every implementing type must also have: other traits, and [constraints](constraints.md) such as `copy` or `new(i32)`, joined with `+`. Implementing the trait implements the traits it requires too, in the same declaration or block, and requirements chain. A bound on the trait meets bounds on the traits it requires. A type that misses a constraint: "'Bounded' requires 'Self: copy'". A trait can't require itself: "'Even' requires itself".
- A trait with nothing of its own to require needs no body.
- A trait that requires another can declare one of that trait's members again, with the same signature and a body. That body is the default for the required trait's member everywhere it's used. When several traits on the way give one, the one from the trait that requires the others wins, and two unrelated ones are an error: "'Eq.==' has defaults in both 'Ranked' and 'Sized'".
- `req` before `fun` or `op` in such a redeclaration removes the default instead: "'Point' needs 'Eq.!='".
- When a type has members of the same name from two traits, a call by that name is ambiguous: "Call to 'size' is ambiguous". `Area(s).size()` calls `Area`'s method, and `Area(Square).unit()` its static function. A trait on its own isn't a value: "Cannot use traits as values".
- A trait can take type parameters, whose defaults can use `Self`, as in `Combine[Rhs = Self]: trait`.
- A `K: trait` parameter takes a trait instead of a type; see [Constraints](constraints.md). `dyn[Trait]` reaches a value of any type that implements it, chosen at run time; see [`dyn`](dyn.md).

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Eq: trait
{
	==: op(a: Self, b: Self) -> bool
}

Shape: trait req Eq
{
	sides: const i32
	area: fun(self) -> f64
	name: fun(self) -> cstr => "shape"

	==: op(a: Self, b: Self) -> bool => a.area() == b.area()
}

Triangle: rec impl Shape
{
	base: f64
	height: f64

	sides: const i32 = 3
	area: fun(self) -> f64 => self.base * self.height / 2.0
}

same[T: Eq]: fun(a: T, b: T) -> bool => a == b

report[T: Shape]: fun(shape: T) => printf("%s: %d sides, area %.1f\n", shape.name(), T.sides, shape.area())

main: fun
{
	report(Triangle(4.0, 3.0))
	printf("%d %d\n", same(Triangle(4.0, 3.0), Triangle(6.0, 2.0)), Triangle(1.0, 1.0) == Triangle(2.0, 2.0))
}
```

```output
shape: 3 sides, area 6.0
1 0
```

## See also

- [Traits](../traits.md) in the guide
- [`impl`](impl.md), [Constraints](constraints.md), [`dyn`](dyn.md)
- [Trait objects](../trait-objects.md), [Constant traits](../constant-functions.md#constant-traits)
