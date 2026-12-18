# Constraints

A constraint after a type parameter's name limits the types it accepts. In return, generic code can do more with those types.

```celvi
~ mod example
~
~ use std.io.printLine
~ use std.cmp.Ord
~
larger[T: Ord + copy]: fun(a: T, b: T) -> T
{
	if a < b
		ret b

	ret a
}

main: fun
{
	printLine("{larger(3, 8)} {larger(2.5, 1.5)}")
}
```

```output
8 2.5
```

## Syntax

```forms
name[T: constraint]: fun(parameters)
name[T: constraint + constraint]: fun(parameters)
Name: trait req constraint + constraint
Name[T: constraint]: impl
```

```forms
Trait    Trait[Type]    const Trait
copy    drop    default    null    ext    atomic
new    new(Type, Type)
enum    enum(Type)
fun[Type -> Type]
trait
```

## The constraints

| Constraint | Accepts | Lets generic code |
| --- | --- | --- |
| `copy` | types not declared `own` that hold nothing that cannot be copied | copy a `T`, use it after passing it on, and read it through a pointer with `*` |
| `drop` | types with a destructor, declared or from a field | |
| `default` | types whose all-zero value is valid | declare a `T` without a value, which starts as zeros, and call `T()` |
| `new` | types with a constructor that takes nothing, or the field-by-field one when they declare none | call `T()` |
| `new(usize)` | types with a constructor that takes exactly those types, built-in conversions included | call `T(64)` |
| `null` | pointers, `cstr`, and `ext fun` types | use `null` as a `T` and compare a `T` with it |
| `ext` | types that can cross into C | use `T` in `ext` signatures |
| `atomic` | types the target can access atomically | load, store, and compare-and-swap a `T` with `atomic`, with updates such as `+=` checked for each type used |
| `enum` | enums without payloads, plain or `ext`, and only `ext` ones for `ext + enum` | convert a `T` to and from integers, and compare with `==` and `!=` |
| `enum(u8)`, `enum(T)` | such enums with that tag type, written or picked by the compiler | as `enum`, and `T(value)` converts to the tag |
| `Shape`, `Iterator[i32]` | types that implement the trait | use its members, reach its static functions and constants through `T`, and call `T(...)` for its constructors |
| `const Shape` | types with an `impl const Shape` | call its members while compiling |
| `fun[i32 -> i32]` | functions, `ext` functions, and closures that can be called that way | call a `T` |
| `trait` | traits, so the parameter takes a trait instead of a type | write `dyn[K]`, and bound other parameters with `T: K` |
| `mod` | modules, so the parameter takes a module instead of a type | describe it with [`modOf(M)`](modof.md#module-parameters) |

A [constraint test](typeof.md#testing-constraints) also takes a record or enum, such as `Box[V]`, which holds for that type.

```celvi
~ mod example
~
~ use std.io.printLine
~
zeroed[T: default]: fun -> T
{
	var value: T
	ret value
}

twice[T: copy]: fun(value: T) -> array[T, 2] => [value, value]

main: fun
{
	val pair = twice(4)
	printLine("{zeroed[i32]()} {pair[0] + pair[1]}")
}
```

```output
0 8
```

## Meeting constraints

A type argument that does not meet a constraint is an error where it is given. The error names the declaration and the constraint, and a note says why.

Inside generic code, a type parameter meets a constraint only if its own constraints say so. A record's or enum's constraints are checked wherever the type is named.

## Combining constraints

Each constraint appears once in a list, and a list has at most one function type. `drop` cannot be combined with `copy`, `atomic`, `ext`, `null`, or `enum`. `trait` cannot be combined with anything.

`atomic` and `ext` imply `copy`, and `enum` implies `copy` and `default`.

## Trait bounds

A trait bound names a trait, with its arguments if it takes any. A `dyn` type is not a trait.

A trait bound also gives the traits that trait requires, so `T: Ord` meets `T: Eq` when `Ord` is `trait req Eq`. Implementing a trait also implements the traits it requires that the type does not have yet.

```celvi
~ mod example
~
~ use std.io.printLine
~
Eq: trait
{
	==: op(a: Self, b: Self) -> bool
}

Ord: trait req Eq
{
	<: op(a: Self, b: Self) -> bool
}

Score: rec impl Ord
{
	points: i32

	==: op(a: Score, b: Score) -> bool => a.points == b.points
	<: op(a: Score, b: Score) -> bool => a.points < b.points
}

same[T: Eq]: fun(a: T, b: T) -> bool => a == b

atLeast[T: Ord + copy]: fun(value: T, low: T) -> bool => same(value, low) || low < value

main: fun
{
	printLine("{atLeast(Score(2), Score(2))} {atLeast(Score(1), Score(5))}")
}
```

```output
true false
```

Naming a trait that another one in the list already requires is redundant. So is naming a constraint that a trait in the list requires of `Self`. Both get a hint, and so does `rec impl Ord + Eq`.

## Constraints in traits

`req` in a trait takes the same constraints, except `trait`, and applies them to every type that implements it. A bound on the trait gives generic code those constraints as well.

## Constraints on `impl` blocks

An `impl` block with stronger constraints than its type adds members only for the instantiations that meet them, as [`impl`](impl.md) describes.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'twin' requires 'T: copy' | A type argument does not meet a constraint. |
| 'Nullable' requires 'T: null' | A record or enum is named with a type argument that does not meet its constraints. |
| 'copy' is required more than once | A constraint appears twice in a list. |
| Cannot combine 'copy' and 'drop' | `drop` is combined with `copy`, `atomic`, `ext`, `null`, or `enum`. |
| Cannot combine 'trait' with other constraints | `trait` is combined with another constraint. |
| Cannot require more than one function type | A list has two function types. |
| 'Point' is not a trait | A bound names something that is not a trait. |
| Cannot use 'dyn' types as constraints | A bound names a `dyn` type. |
| Redundant 'Eq' | A trait in the list, or in `rec impl`, is already required by another one. This is a hint. |
| Redundant 'copy' | A trait in the list already requires the constraint of `Self`. This is a hint. |
| Cannot use 'trait' in 'req' | A trait's `req` names `trait`. |
| 'Copyable' requires 'Self: copy' | A type implements a trait whose `req` it does not meet. |
| Cannot use 'T' in 'ext' signatures | A type parameter without `ext` appears in an `ext` signature. |
| 'i32' is not a trait | A type is given for a `trait` parameter. |
| 'Token' can't be copied | The note for an unmet `copy`. |
| 'i32' has no destructor | The note for an unmet `drop`. |
| 'Fixed' has no default | The note for an unmet `default`. |
| 'Fixed' has no constructor without parameters | The note for an unmet `new`. |
| 'bool' has no constructor taking 'usize' | The note for an unmet `new(usize)`. |
| 'i32' has no null | The note for an unmet `null`. |
| 'Token' can't be used in 'ext' signatures | The note for an unmet `ext`. |
| 'Fixed' can't be accessed atomically | The note for an unmet `atomic`. |
| 'Fixed' isn't an enum | The note for an unmet `enum` when the type is not an enum. |
| 'Shape' has payloads | The note for an unmet `enum` when the enum has payloads. |
| 'Socket' has no tag type | The note for an unmet `enum` when the enum has no tag type. |
| 'Wide' has the tag type 'u16' | The note for an unmet `enum(u8)`. |
| 'i32' doesn't implement 'Shape' | The note for an unmet trait bound. |
| 'Rock' doesn't implement 'const Shape' | The note for an unmet `const` trait bound. |
| 'i32' doesn't implement 'fun[i32 -> i32]' | The note for an unmet function type. |

## See also

- [Constraints](../generics.md#constraints) in the guide
- [Type parameters](type-parameters.md), [Value parameters](value-parameters.md)
- [`trait`](trait.md), [`impl`](impl.md), [`ext`](ext.md), [`atomic`](atomic.md)
- [Using traits in generic code](../traits.md#using-traits-in-generic-code), [Constraints on Self](../traits.md#constraints-on-self), [Constant traits](../constant-functions.md#constant-traits)
- [The `T: ext` constraint](../calling-c.md#the-t-ext-constraint), [Generic code and `T: atomic`](../atomics.md#generic-code-and-t-atomic), [A function type as a constraint](../closures.md#a-function-type-as-a-constraint), [Trait parameters](../trait-objects.md#trait-parameters)
- [Testing constraints](typeof.md#testing-constraints) on a type description
