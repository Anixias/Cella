# Type parameters

Type parameters in brackets after a declaration's name make it generic. The declaration works for every type it is given, and each set of type arguments gets its own compiled copy.

```celvi
~ mod example
~
~ use std.io.printLine
~
Pair[A, B]: rec
{
	first: A
	second: B
}

swap[A, B]: fun(pair: Pair[A, B]) -> Pair[B, A] => Pair(pair.second, pair.first)

main: fun
{
	val pair = swap(Pair(1, true))
	printLine("{pair.first} {pair.second}")
}
```

```output
true 1
```

## Syntax

```forms
name[T]: fun(parameters) -> Type
Name[T, U]: rec
Name[T]: enum
Name[T: constraint]: union
Name[T]: trait
Name[T: constraint]: impl
```

```forms
Name[T, U = T]: rec
name[I: Trait[T]]: fun(parameters)
```

```forms
name[Type](arguments)
name(arguments)
Name[Type, Type]
Name[Type].member
```

## Declarations

Functions, methods, records, enums, unions, traits, and `impl` blocks take type parameters, in brackets after the name and separated by commas. A method's type parameters come beside its type's, and cannot reuse their names.

An operator takes type parameters only when its operands decide them. Globals, constants, fields, properties, constructors, destructors, `ext` functions, and `ext enum`s take none.

Inside the declaration, a type parameter is a type like any other. Its name hides a type with the same name.

## Type arguments

A call writes all of its type arguments or none of them, except that arguments with defaults can be left off the end. Unwritten arguments are inferred from the arguments, then from the type the result is expected to have.

When several arguments decide one parameter, the type they all convert to wins. A literal takes the type of the others, and two integer types widen to the larger one.

```celvi
~ mod example
~
~ use std.io.printLine
~
pick[T]: fun(useFirst: bool, a: T, b: T) -> T
{
	if useFirst
		ret a

	ret b
}

main: fun
{
	val small: i32 = 3
	val large: i64 = 4000000000
	val word = pick[str](true, "yes", "no")
	printLine("{pick(false, small, large)} {word}")
}
```

```output
4000000000 yes
```

A generic type is named with its arguments, as in `Pair[u8, bool]`. It can also get them from a constructor or a case, as in `Pair(1, 2.5)` or `Option.some(true)`. Static members are reached through an instantiation, as in `Counted[i32].made`.

## Checking and instantiation

A generic body is checked once, where it is declared, against what every type allows. Without [constraints](constraints.md), a `T` can be moved, stored in fields and arrays, pointed to, and measured with `sizeOf`. It cannot be copied or used with operators or members.

Each instantiation is its own type, with its own layout, code, and static fields. A function that would need endless instantiations, such as one that calls itself with a bigger type each time, is an error.

## Defaults

`= Type` gives a parameter a default, which fills it only when nothing else settles it. Parameters with defaults come last. A default must meet the parameter's constraints.

A default can use the parameters before it, the owning type's parameters in a method, and `Self` in a trait. It cannot use itself or later parameters.

```celvi
~ mod example
~
~ use std.io.printLine
~
Pair[A, B = A]: rec
{
	first: A
	second: B
}

main: fun
{
	val same = Pair[i32](1, 2)
	printLine("{same.first + same.second} {sizeOf(Pair[u8])} {sizeOf(Pair[i64, u8])}")
}
```

```output
3 2 16
```

A type whose parameters all have defaults is written by its name alone, so `Name[]` is redundant. Messages leave out trailing arguments that equal their defaults.

An `impl` block names every parameter of its type, and gives none a default. Its constraints decide which instantiations get its members, as [`impl`](impl.md) describes.

## Overloads

Generic and plain overloads can share a name. A call takes the plain one when its arguments already have its parameter types. Otherwise it prefers a generic one to a conversion.

```celvi
~ mod example
~
~ use std.io.printLine
~
describe: fun(value: i32) -> str => "plain"
describe[T]: fun(value: T) -> str => "generic"

main: fun
{
	val number: i32 = 1
	val byte: u8 = 1
	printLine("{describe(number)} {describe(byte)}")
}
```

```output
plain generic
```

Overloads that differ only in their type parameters' names have the same signature. Overloads that a call reaches the same way, with or without a defaulted argument, are an error.

## Parameters declared in bounds

In a bound's brackets, a name that does not name anything else declares a new parameter. `[I: Iterator[T]]` declares `T`, inferred from the arguments, then from `I`'s implementation. `T` gets the constraints the trait puts on that position, and can add its own, as in `[I: Iterator[T: copy]]`. The same rule declares names in the brackets of [tests on types](typeof.md#testing-constraints).

## Types that share a name

Types can share a name when their parameter lists differ in length, or in which positions take [values](value-parameters.md). So can traits. The arguments pick the declaration.

The name alone means the declaration that takes no arguments, counting one whose parameters all have defaults. When there is no such declaration, the name needs arguments.

Parameter lists that could take the same arguments are an error. A type and a trait cannot share a name.

## Diagnostics

| Message | Cause |
| --- | --- |
| Type parameter 'T' is declared more than once | A method's type parameter reuses a name of its type's. |
| Cannot infer 'T' from the operands of '-' | An operator's type parameter is not decided by its operands. |
| Cannot declare type parameters on constructors | A declaration that takes no type parameters declares some. |
| Cannot infer 'T' for 'make' | A type argument is not written and cannot be inferred. |
| 'make' takes one generic argument | A call writes the wrong number of type arguments. |
| Cannot infer 'T' for 'same' from 'i32' and 'bool' | The arguments that decide one parameter have no type they all convert to. |
| Instantiating 'nest' never ends | A function would need endless instantiations. |
| No operation defined for '+' between 'T' and 'integer literal' | Generic code uses an operator on a type parameter whose constraints do not allow it. |
| 'same' is declared more than once with the same signature | Overloads differ only in their type parameters' names. |
| Cannot take parameters without defaults after parameters with defaults | A parameter without a default follows one with a default. |
| Cannot use 'U' in defaults of earlier parameters | A default uses itself or a later parameter. |
| Redundant '[]' | A type whose parameters all have defaults is written with empty brackets. This is a hint. |
| 'first' overloads cannot accept the same arguments | A call reaches two overloads the same way, with or without a defaulted argument. |
| Cannot declare defaults in impl blocks | An `impl` block gives a parameter a default. |
| No 'Pair' takes 3 generic arguments | No type of that name takes the arguments written. |
| 'Pair' needs generic arguments | A name is used alone, and no type of that name takes no arguments. |
| 'Box' declarations cannot take the same generic arguments | Types that share a name have parameter lists that could take the same arguments. |
| 'Box' is declared more than once in this module | Types that share a name have parameter lists that are alike. |

## See also

- [Generics](../generics.md) in the guide
- [Value parameters](value-parameters.md), [Constraints](constraints.md)
- [`impl`](impl.md), [`trait`](trait.md)
- [Generic traits](../traits.md#generic-traits)
