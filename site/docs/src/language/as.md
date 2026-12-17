# `as`

`as: op` declares an implicit conversion. It runs on its own wherever a value of one type is used as another.

```celvi
~ mod example
~
~ use std.io.printLine
~
Id: rec
{
	value: i32

	as: op(self) -> i32 => self.value
}

main: fun
{
	val id = Id(4)
	val plain: i32 = id
	printLine("{plain} {id + 1}")
}
```

```output
4 5
```

## Syntax

```forms
as: op(self) -> Target => value
as: op(mut self) -> Target => value
as: op(own self) -> Target => value

as: op(value: Source) -> Name => value
```

## Out of a type and into a type

With a receiver, `as` converts the declaring type to `Target`, and takes no other parameters. Without a receiver, it takes exactly one parameter and converts that parameter's type to the declaring type `Name`, which it must return.

Records, enums, unions, traits, and extension blocks can declare conversions.

```celvi
~ mod example
~
~ use std.io.printLine
~
Arg: enum
{
	int(value: i64)
	flag(value: bool)

	as: op(value: i64) -> Arg => int(value)
	as: op(value: bool) -> Arg => flag(value)
}

log: fun(arg: Arg) => match arg
{
	int(val n) => printLine("int {n}")
	flag(val b) => printLine("flag {b}")
}

main: fun
{
	log(5)
	log(true)
}
```

```output
int 5
flag true
```

## Where conversions run

A conversion runs wherever its source type is used as its target type. That includes a declaration with a type, an assignment, an argument, a returned value, an array element, an operand, and a condition. `Target(value)` runs it too. [Conversions](conversions.md) covers using them, and the built-in ones.

An overload that takes the value's own type wins over one that needs a conversion, and type parameters are inferred from the value's own type. `.` never looks through a conversion, and a conversion cannot be called by name.

## Receivers

`self` converts the value where it is, so a temporary it converts lives until the end of the block. `mut self` can change the value, and must return a writable pointer, a record, an enum, or a union. `own self` takes the value, which moves it if it cannot be copied.

## No chaining

Conversions never chain. A value converts at most once, so two conversions in a row are never found.

```celvi error
~ mod example
~
~ Id: rec
~ {
~ 	value: i32
~
~ 	as: op(self) -> i32 => self.value
~ }
~
~ Arg: enum
~ {
~ 	int(value: i64)
~
~ 	as: op(value: i64) -> Arg => int(value)
~ }
~
~ log: fun(arg: Arg)
~ {
~ }
~
main: fun
{
	val count: i32 = 5
	log(count)
	val wide: i64 = Id(4)
}
```

```errors
Cannot convert type 'i32' to 'Arg'
Cannot convert type 'Id' to 'i64'
```

## Constructors and ambiguity

When `Name` has both a constructor and an `as` that take the same type, `Name(value)` calls the constructor. The `as` then runs only implicitly, and `Name(value)` inside it does not call itself.

When the source type has an `as` to the target, and the target has an `as` or a constructor from the source, neither wins. Several `as` conversions out of one type can leave an operator with more than one way to go.

An `as` does not meet a `T: new(Source)` constraint. A constructor or a `new` conversion does.

## Declaration rules

A type cannot convert to itself, declare two conversions between the same types, or declare both an `as` and a [`new`](new.md) conversion to one target.

Where the language already converts between two types, no type can declare a conversion between them. That covers two number types, and an enum without payloads and an integer type.

A conversion whose body converts its own parameter to its own target again would call itself forever. The `SelfConversion` lint reports it, a warning by default.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot take parameters in 'as' operators with 'self' | An `as` with a receiver takes other parameters. |
| 'as' operators need 'self' or one parameter | An `as` without a receiver does not take exactly one parameter. |
| Cannot return 'i32' from 'as' operators without 'self' | An `as` without a receiver does not return the declaring type. |
| Cannot return 'i32' from 'as' with 'mut self' | An `as` with `mut self` returns something other than a writable pointer, a record, an enum, or a union. |
| Cannot convert type 'i32' to 'Arg' | A value would need two conversions in a row. |
| Type 'Slot' has no member 'hp' | `.` is used to reach a member of a conversion's target. |
| Type 'Id' has no member 'as' | A conversion is called by name. |
| Cannot convert 'Text' to itself | A type declares a conversion to itself. |
| Conversion to 'u16' with 'self' is declared more than once in 'Text' | A type declares two conversions between the same types. |
| Cannot declare both 'as' and 'new' conversions to 'u32' | A type declares both an `as` and a `new` conversion to one target. |
| Conversion to 'i32' is built in | A type declares a conversion out of it that the language already has. |
| Conversion from 'i32' is built in | A type declares a conversion into it that the language already has. |
| Conversion from 'Source' to 'Name' is ambiguous | An implicit conversion is declared by both the source and the target. |
| Conversion to 'Label' is ambiguous | A written conversion, such as `Label(value)`, is declared by both the source and the target. |
| Operation '-' on 'Wide' is ambiguous | Several `as` conversions out of one type give an operator more than one way to go. |
| Conversion 'as' calls itself | A conversion's body converts its own parameter to its own target again. This is a warning from the `SelfConversion` lint. |

## See also

- [Declaring conversions](../conversions.md#declaring-conversions) in the guide
- [Conversions](conversions.md), [`new`](new.md)
- [Lints](project-settings.md#lints) in project settings
