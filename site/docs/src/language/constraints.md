# Constraints

A constraint after a type parameter's name limits the types it accepts, and in return lets generic code do more with them.

## Forms

```forms
name[T: constraint]: fun(parameters)
name[T: constraint + constraint]: fun(parameters)
Name: trait req constraint + constraint
Name[T: constraint]: impl
```

The constraints:

```forms
Trait    Trait[Type]    const Trait
copy    drop    default    null    ext    atomic
new    new(Type, Type)
enum    enum(Type)
fun[Type -> Type]
trait
```

## Rules

- A type argument that doesn't meet a constraint is an error where it's given, naming the declaration and the constraint: "'twin' requires 'T: copy'". A note says why, as the table below shows.
- Inside generic code, a type parameter meets a constraint only if its own constraints say so. A record's or enum's constraints are checked wherever the type is named: "'Nullable' requires 'T: null'".
- Each constraint appears once in a list: "'copy' is required more than once". `drop` can't be combined with `copy`, `atomic`, `ext`, `null` or `enum`: "Cannot combine 'copy' and 'drop'". `trait` can't be combined with anything: "Cannot combine 'trait' with other constraints". A list has at most one function type: "Cannot require more than one function type".
- `atomic` and `ext` imply `copy`, and `enum` implies `copy` and `default`.
- A trait bound names a trait, with its arguments if it takes any: "'Point' is not a trait". A `dyn` type isn't a trait: "Cannot use 'dyn' types as constraints".
- A trait bound also gives the traits that trait requires, so `T: Ord` meets `T: Eq` when `Ord` is `trait req Eq`. Naming a trait that another one in the list already requires gets the hint "Redundant 'Eq'", and naming a constraint that a trait in the list requires of `Self` gets one too, such as "Redundant 'copy'". Implementing a trait also implements the traits it requires that the type doesn't have yet, so `rec impl Ord + Eq` gets the same hint.
- `req` in a trait takes the same constraints, except `trait` ("Cannot use 'trait' in 'req'"), and applies them to every type that implements it: "'Copyable' requires 'Self: copy'". A bound on the trait gives generic code those constraints as well.
- An `impl` block with stronger constraints than its type adds members only for the instantiations that meet them (see [`impl`](impl.md)).

## The constraints

| Constraint | Accepts | Lets generic code | Note when unmet |
| --- | --- | --- | --- |
| `copy` | types not declared `own` that hold nothing that can't be copied | copy a `T`, use it after passing it on, and read it through a pointer with `*` | "'Token' can't be copied" |
| `drop` | types with a destructor, declared or from a field | | "'i32' has no destructor" |
| `default` | types whose all-zero value is valid | declare a `T` without a value, which starts as zeros, and call `T()` | "'Fixed' has no default" |
| `new` | types with a constructor that takes nothing, or the field-by-field one when they declare none | call `T()` | "'Fixed' has no constructor without parameters" |
| `new(usize)` | types with a constructor that takes exactly those types, built-in conversions included | call `T(64)` | "'bool' has no constructor taking 'usize'" |
| `null` | pointers, `cstr` and `ext fun` types | use `null` as a `T` and compare a `T` with it | "'i32' has no null" |
| `ext` | types that can cross into C | use `T` in `ext` signatures, which otherwise is "Cannot use 'T' in 'ext' signatures" | "'Token' can't be used in 'ext' signatures" |
| `atomic` | types the target can access atomically | load, store and compare-and-swap a `T` with `atomic`; updates such as `+=` are checked for each type used | "'Fixed' can't be accessed atomically" |
| `enum` | enums without payloads, plain or `ext`; `ext + enum` accepts only `ext` ones | convert a `T` to and from integers, and compare with `==` and `!=` | "'Fixed' isn't an enum", "'Shape' has payloads", "'Socket' has no tag type" |
| `enum(u8)`, `enum(T)` | such enums with that tag type, written or picked by the compiler | as `enum`, and `T(value)` converts to the tag | "'Wide' has the tag type 'u16'" |
| `Shape`, `Iterator[i32]` | types that implement the trait | use its members, its static functions and constants through `T`, and `T(...)` for its constructors | "'i32' doesn't implement 'Shape'" |
| `const Shape` | types with an `impl const Shape` | call its members while compiling | "'Rock' doesn't implement 'const Shape'" |
| `fun[i32 -> i32]` | functions, `ext` functions and closures that can be called that way | call a `T` | "'i32' doesn't implement 'fun[i32 -> i32]'" |
| `trait` | traits: the parameter takes a trait instead of a type | write `dyn[K]`, and bound other parameters with `T: K` | the error is "'i32' is not a trait" |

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

i32: impl Ord

same[T: Eq]: fun(a: T, b: T) -> bool => a == b

atLeast[T: Ord + copy]: fun(value: T, low: T) -> bool => same(value, low) || low < value

largest[T: Ord + copy, const length: usize]: fun(values: array[T, length]) -> T
{
	var best = values[0]
	for value in values
	{
		if best < value
			best = value
	}

	ret best
}

zeroed[T: default]: fun -> T
{
	var value: T
	ret value
}

main: fun
{
	val scores = [Score(3), Score(9), Score(4)]
	printf("%d %d\n", largest(scores).points, largest([5, 2, 8]))
	printf("%d %d %d\n", atLeast(Score(2), Score(2)), atLeast(1, 5), zeroed[i32]())
}
```

```output
9 8
1 0 0
```

```celvi error
~ mod example
~
Token: own rec
{
	id: i32

	drop: op
	{
	}
}

Copyable: trait req copy

Token: impl Copyable

twin[T: copy]: fun(value: T) -> i32 => 1

hold[T: copy + drop]: fun -> i32 => 0

forward[T]: fun(value: T) -> i32 => twin(value)

main: fun
{
	twin(Token(1))
}
```

```errors
'Copyable' requires 'Self: copy'
Cannot combine 'copy' and 'drop'
Cannot combine 'copy' and 'drop'
'twin' requires 'T: copy'
'twin' requires 'T: copy'
```

## See also

- [Constraints](../generics.md#constraints) in the guide
- [Type parameters](type-parameters.md), [Value parameters](value-parameters.md)
- [`trait`](trait.md), [`impl`](impl.md), [`ext`](ext.md), [`atomic`](atomic.md)
- [Using traits in generic code](../traits.md#using-traits-in-generic-code), [Constraints on Self](../traits.md#constraints-on-self), [Constant traits](../constant-functions.md#constant-traits)
- [The `T: ext` constraint](../calling-c.md#the-t-ext-constraint), [Generic code and `T: atomic`](../atomics.md#generic-code-and-t-atomic), [A function type as a constraint](../closures.md#a-function-type-as-a-constraint), [Trait parameters](../trait-objects.md#trait-parameters)
