# `impl`

`impl` makes a type implement traits, and an `impl` block without a trait adds members to a type.

## Forms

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

## Rules

- A type implements a trait in its own declaration, as in `Circle: rec impl Shape`, or in a separate block, as in `Circle: impl Shape`, which can name any type, built-in types included. Several traits are joined with `+`.
- The type must have every requirement that has no default: "'Missing' needs 'Shape.sides'". Members it already has count, so a block only supplies the rest, and one with nothing to supply has no body. A member must match its requirement's signature: "'area' doesn't match 'Shape.area'".
- A block that implements a trait holds only the trait's members and `pvt` helpers: "'extra' isn't a member of 'Shape'", "Cannot declare fields in impl blocks", "Cannot declare static fields in impl blocks", "Cannot declare constructors in trait impls", "Cannot declare destructors in impl blocks".
- The trait's members become members of the type, so they can be called outside generic code too.
- A type implements a trait at most once: "'Twice' implements 'Shape' more than once".
- For a generic type, `Box[T]: impl Show` covers every instantiation, `Box[T: Show]: impl Show` only those that meet its constraints, and `Box[i32]: impl Show` only `Box[i32]`. Two that cover the same type, such as `Box[T]` and `Box[i32]`: "'Box[i32]' implements 'Show' more than once".
- A blanket implementation, `[T]: impl Trait`, covers every type, and `[T: Constraint]` the types that meet its constraints. It takes exactly one type parameter: "Blanket impls take one type parameter". Its body can only use what its constraints allow. A type parameter gets the trait when its bounds meet the blanket's constraints.
- A type's own implementation always wins over a blanket one, and the more constrained of two blankets wins for the types it covers. Two blankets that can't be ranked: "'T' implements 'Describe' more than once".
- An implementation must be in the project that declares the trait or the one that declares the type: "'Shape' and 'f64' are both declared in other projects". A blanket one must be in the trait's project: "'Shape' is declared in another project".
- `impl const Trait` promises that every member is constant, "'score' must be 'const' in 'impl const Score'", and only it meets a `T: const Trait` bound.
- A block without a trait on a type from another module, a built-in type or `[T]` is an extension. It can add methods, static functions, properties, operators, constants and conversions, but no fields, static fields, constructors or destructors: "Cannot declare constructors in extension blocks".
- Extensions apply only in their own module and in files that import that module or a name from it, with `use` or the project's `Imports` list. Anywhere else: "Type 'i32' has no member 'doubled'". A visibility word before `impl`, as in `i32: pvt impl`, applies to every member.
- A type's own member wins over an extension with the same signature, and extensions with other signatures overload it. Two imported extensions with the same signature make a call ambiguous: "Call to 'doubled' is ambiguous".
- In the type's own module, a block without a trait adds members, constructors included, that exist only for instantiations that meet its constraints, such as `Pair[T: copy]: impl` or `Pair[i32]: impl`. Using one on another instantiation: "Type 'Pair[f64]' has no member 'sum'". A block that adds no constraints: "Cannot declare 'impl' blocks that add no bounds".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Show: trait
{
	show: fun(self) -> i32
}

Describe: trait
{
	describe: fun(self) -> cstr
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

Pair[i32]: impl
{
	product: fun(self) -> i32 => self.a * self.b
}

[T]: impl Describe
{
	describe: fun(self) -> cstr => "value"
}

[T: Show]: impl Describe
{
	describe: fun(self) -> cstr => "showable"
}

main: fun
{
	val p = Pair(3, 4)
	printf("%d %d %d\n", p.show(), Pair(p, p).show(), p.product())
	printf("%s %s\n", p.describe(), 2.5.describe())
}
```

```output
7 14 12
showable value
```

## See also

- [Implementing a trait](../traits.md#implementing-a-trait) in the guide
- [`trait`](trait.md), [Constraints](constraints.md), [Visibility](visibility.md)
- [Blanket implementations](../traits.md#blanket-implementations), [Extension methods](../traits.md#extension-methods), [Adding members under bounds](../generics.md#adding-members-under-bounds)
