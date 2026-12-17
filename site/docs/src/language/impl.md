# `impl`

`impl` makes a type implement traits. An `impl` block without a trait adds members to a type.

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

main: fun
{
	printLine("{Square(1.5).area()}")
}
```

```output
2.25
```

## Syntax

Implementing traits:

```forms
Name: rec impl Trait + Trait { ... }
Name: enum impl Trait { ... }
Name: union impl Trait { ... }

Type: impl Trait
Type: impl Trait
{
	members
}

Type[T]: impl Trait { ... }
Type[T: Constraint]: impl Trait { ... }
Type[Argument]: impl Trait { ... }
[T]: impl Trait { ... }
[T: Constraint]: impl Trait { ... }
Type: impl const Trait { ... }
```

Adding members:

```forms
Type: impl { members }
[T]: impl { members }
Type[T: Constraint]: impl { members }
```

## Implementing a trait

A type implements a trait in its own declaration, as in `Circle: rec impl Shape`, or in a separate block, as in `Circle: impl Shape`. A separate block can name any type, built-in types included. Several traits are joined with `+`.

The trait's members become members of the type, so they can be called outside generic code too. A type implements a trait at most once.

An implementation must be in the project that declares the trait or the project that declares the type.

## Requirements

The type must have every requirement that has no default. Members it already has count, so a block only supplies the rest, and a block with nothing to supply has no body. Each member must match its requirement's signature.

A block that implements a trait holds only the trait's members and `pvt` helpers. It cannot declare fields, static fields, constructors, or destructors.

`impl const Trait` promises that every member is constant. Only such an implementation meets a `T: const Trait` bound.

## Generic types

For a generic type, `Box[T]: impl Show` covers every instantiation, `Box[T: Show]: impl Show` only those that meet its constraints, and `Box[i32]: impl Show` only `Box[i32]`. Two implementations that cover the same type, such as `Box[T]` and `Box[i32]`, are an error.

```celvi
~ mod example
~
~ use std.io.printLine
~
Show: trait
{
	show: fun(self) -> i32
}

i32: impl Show
{
	show: fun(self) -> i32 => self
}

Pair[T]: rec
{
	a: T
	b: T
}

Pair[T: Show]: impl Show
{
	show: fun(self) -> i32 => self.a.show() + self.b.show()
}

main: fun
{
	val pair = Pair(3, 4)
	printLine("{pair.show()} {Pair(pair, pair).show()}")
}
```

```output
7 14
```

## Blanket implementations

A blanket implementation, `[T]: impl Trait`, covers every type, and `[T: Constraint]: impl Trait` covers the types that meet its constraints. It takes exactly one type parameter, and its body can only use what its constraints allow. A type parameter gets the trait when its bounds meet the blanket's constraints.

A type's own implementation always wins over a blanket one. Of two blankets, the more constrained one wins for the types it covers. Two blankets that cannot be ranked are an error.

A blanket implementation must be in the trait's project.

```celvi
~ mod example
~
~ use std.io.printLine
~
~ Show: trait
~ {
~ 	show: fun(self) -> i32
~ }
~
~ i32: impl Show
~ {
~ 	show: fun(self) -> i32 => self
~ }
~
Describe: trait
{
	describe: fun(self) -> str
}

[T]: impl Describe
{
	describe: fun(self) -> str => "value"
}

[T: Show]: impl Describe
{
	describe: fun(self) -> str => "showable"
}

bool: impl Describe
{
	describe: fun(self) -> str => "flag"
}

main: fun
{
	printLine("{5.describe()} {2.5.describe()} {true.describe()}")
}
```

```output
showable value flag
```

## Extensions

A block without a trait on a type from another module, a built-in type, or `[T]` is an extension. It can add methods, static functions, properties, operators, constants, and conversions. It cannot add fields, static fields, constructors, or destructors.

```celvi
~ mod example
~
~ use std.io.printLine
~
i32: impl
{
	doubled: fun(self) -> i32 => self * 2
}

main: fun
{
	printLine("{21.doubled()}")
}
```

```output
42
```

An extension applies only in its own module and in files that import that module or a name from it, with `use` or the project's `Imports` list. A visibility word before `impl`, as in `i32: pvt impl`, applies to every member.

A type's own member wins over an extension with the same signature, and extensions with other signatures overload it. Two imported extensions with the same signature make a call ambiguous.

## Members under bounds

In the type's own module, a block without a trait adds members, constructors included, that exist only for the instantiations that meet its constraints, as in `Pair[T: copy]: impl` or `Pair[i32]: impl`. Other instantiations do not have them. Such a block must add constraints.

```celvi
~ mod example
~
~ use std.io.printLine
~
Pair[T]: rec
{
	a: T
	b: T
}

Pair[i32]: impl
{
	product: fun(self) -> i32 => self.a * self.b
}

main: fun
{
	printLine("{Pair(3, 4).product()}")
}
```

```output
12
```

## Diagnostics

| Message | Cause |
| --- | --- |
| 'Missing' needs 'Shape.sides' | A requirement without a default is missing. |
| 'area' doesn't match 'Shape.area' | A member's signature differs from its requirement's. |
| 'extra' isn't a member of 'Shape' | A trait implementation declares a member the trait does not have. |
| Cannot declare fields in impl blocks | An `impl` block declares a field. |
| Cannot declare static fields in impl blocks | An `impl` block declares a static field. |
| Cannot declare constructors in trait impls | A trait implementation declares a constructor. |
| Cannot declare destructors in impl blocks | An `impl` block declares a destructor. |
| 'Twice' implements 'Shape' more than once | A type implements a trait twice. |
| 'Box[i32]' implements 'Show' more than once | Two implementations for a generic type cover the same instantiation. |
| Blanket impls take one type parameter | A blanket implementation has more than one type parameter. |
| 'T' implements 'Describe' more than once | Two blanket implementations cannot be ranked. |
| 'Shape' and 'f64' are both declared in other projects | An implementation is in neither the trait's project nor the type's. |
| 'Shape' is declared in another project | A blanket implementation is outside the trait's project. |
| 'score' must be 'const' in 'impl const Score' | A member of an `impl const` implementation is not constant. |
| Cannot declare constructors in extension blocks | An extension declares a constructor. |
| Type 'i32' has no member 'doubled' | An extension is used where it does not apply. |
| Call to 'doubled' is ambiguous | Two imported extensions have the same signature. |
| Type 'Pair[f64]' has no member 'sum' | A member added under bounds is used on an instantiation that does not meet them. |
| Cannot declare 'impl' blocks that add no bounds | A block without a trait in the type's own module adds no constraints. |

## See also

- [Implementing a trait](../traits.md#implementing-a-trait) in the guide
- [`trait`](trait.md), [Constraints](constraints.md), [Visibility](visibility.md)
- [Blanket implementations](../traits.md#blanket-implementations), [Extension methods](../traits.md#extension-methods), [Adding members under bounds](../generics.md#adding-members-under-bounds)
