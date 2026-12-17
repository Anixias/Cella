# Type parameters

Type parameters in brackets after a declaration's name make it generic: it works for every type it's given, and each set of type arguments gets its own compiled copy.

## Forms

```forms
name[T]: fun(parameters) -> Type
Name[T, U]: rec
Name[T]: enum
Name[T: constraint]: union
Name[T]: trait
Name[T: constraint]: impl
```

Defaults, and a parameter declared inside a bound:

```forms
Name[T, U = T]: rec
name[I: Trait[T]]: fun(parameters)
```

Type arguments, written or inferred:

```forms
name[Type](arguments)
name(arguments)
Name[Type, Type]
Name[Type].member
```

## Rules

- Functions, methods, records, enums, unions, traits and `impl` blocks take type parameters, in brackets after the name and separated by commas. A method's parameters come beside its type's and can't reuse their names: "Type parameter 'T' is declared more than once".
- An operator takes them only when its operands decide them: "Cannot infer 'T' from the operands of '-'". Globals, constants, fields, properties, constructors, destructors, `ext` functions and `ext enum`s take none: "Cannot declare type parameters on constructors".
- Inside the declaration, a type parameter is a type like any other. Its name hides a type with the same name.
- A call writes all of its type arguments or none of them; ones with defaults can be left off the end. Unwritten arguments are inferred from the arguments, then from the type the result is expected to have: "Cannot infer 'T' for 'make'". The wrong number is an error: "'make' takes one generic argument".
- When several arguments decide one parameter, the type they all convert to wins: a literal takes the type of the others, and two integer types widen to the larger one. With no such type: "Cannot infer 'T' for 'same' from 'i32' and 'bool'".
- A generic type is named with its arguments, `Pair[u8, bool]`, or gets them from a constructor or a case, `Pair(1, 2.5)` or `Option.some(true)`. Static members are reached through an instantiation, `Counted[i32].made`.
- Each instantiation is its own type, with its own layout, code and static fields.
- A generic body is checked once, where it's declared, against what every type allows. Without [constraints](constraints.md), a `T` can be moved, stored in fields and arrays, pointed to and measured with `sizeOf`, but not copied or used with operators or members: "No operation defined for '+' between 'T' and 'integer literal'".
- A function that would need endless instantiations, such as one that calls itself with a bigger type each time, is an error: "Instantiating 'nest' never ends".
- Generic and plain overloads can share a name. A call takes the plain one when its arguments already have its parameter types, and otherwise prefers a generic one to a conversion. Overloads that differ only in their type parameters' names have the same signature: "'same' is declared more than once with the same signature".
- `= Type` gives a parameter a default, which fills it only when nothing else settles it. Parameters with defaults come last: "Cannot take parameters without defaults after parameters with defaults". A default can use the parameters before it, the owning type's parameters in a method, and `Self` in a trait, but not itself or later ones: "Cannot use 'U' in defaults of earlier parameters". It must meet the parameter's constraints.
- A type whose parameters all have defaults is written by its name alone; `Name[]` gets the hint "Redundant '[]'". Messages leave out trailing arguments that equal their defaults.
- Overloads that a call reaches the same way, with or without a defaulted argument, are an error: "'first' overloads cannot accept the same arguments".
- An `impl` block names every parameter of its type, and gives none a default: "Cannot declare defaults in impl blocks". Its constraints decide which instantiations get its members (see [`impl`](impl.md)).
- In a bound's brackets, a name that doesn't name anything else declares a new parameter: `[I: Iterator[T]]` declares `T`, inferred from the arguments, then from `I`'s implementation. It gets the constraints the trait puts on that position, and can add its own: `[I: Iterator[T: copy]]`.
- Types can share a name when their parameter lists differ in length, or in which positions take [values](value-parameters.md); so can traits. The arguments pick the declaration: "No 'Pair' takes 3 generic arguments". The name alone means the one that takes none, counting one whose parameters all have defaults, and needs arguments when there's no such one: "'Pair' needs generic arguments". Lists that could take the same arguments are an error: "'Box' declarations cannot take the same generic arguments", or "'Box' is declared more than once in this module" when they're alike. A type and a trait can't share a name.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Pair[A, B = A]: rec
{
	first: A
	second: B

	swapped: fun(own self) -> Pair[B, A] => Pair(self.second, self.first)
}

pick[T]: fun(useFirst: bool, a: T, b: T) -> T
{
	if useFirst
		ret a

	ret b
}

main: fun
{
	val same = Pair[i32](1, 2)
	val flipped = Pair(2.5, 'x').swapped()
	val small: i32 = 3
	val large: i64 = 4000000000
	printf("%d %d | %c %.1f\n", same.first, same.second, flipped.first, flipped.second)
	printf("%lld %s\n", pick(false, small, large), pick[cstr](true, "yes", "no"))
	printf("%zu %zu\n", sizeOf(Pair[u8]), sizeOf(Pair[i64, u8]))
}
```

```output
1 2 | x 2.5
4000000000 yes
2 16
```

## See also

- [Generics](../generics.md) in the guide
- [Value parameters](value-parameters.md), [Constraints](constraints.md)
- [`impl`](impl.md), [`trait`](trait.md)
- [Generic traits](../traits.md#generic-traits)
