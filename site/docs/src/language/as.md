# `as`

`as: op` declares an implicit conversion, one that happens on its own wherever a value of one type is used as another.

## Forms

```forms
as: op(self) -> Target => value
as: op(mut self) -> Target => value
as: op(own self) -> Target => value

as: op(value: Source) -> Name => value
```

## Rules

- With a receiver, `as` converts the declaring type to `Target`. It takes no other parameters: "Cannot take parameters in 'as' operators with 'self'".
- Without a receiver, it takes exactly one parameter, "'as' operators need 'self' or one parameter", and converts that parameter's type to the declaring type `Name`, which it must return: "Cannot return 'i32' from 'as' operators without 'self'".
- Records, enums, unions, traits and extension blocks can declare conversions.
- A conversion runs wherever its source type is used as its target type: a declaration with a type, an assignment, an argument, a returned value, an array element, an operand or a condition. `Target(value)` runs it too. [Conversions](conversions.md) covers using them, and the built-in ones.
- `self` converts the value where it is, so a temporary it converts lives until the end of the block. `mut self` can change the value, and must return a writable pointer, a record, an enum or a union: "Cannot return 'i32' from 'as' with 'mut self'". `own self` takes the value, which moves it if it can't be copied.
- Conversions never chain. A value converts at most once, so two in a row are never found: "Cannot convert type 'i32' to 'Arg'".
- An overload that takes the value's own type wins over one that needs a conversion, and type parameters are inferred from the value's own type. `.` never looks through a conversion, "Type 'Slot' has no member 'hp'", and a conversion can't be called by name: "Type 'Id' has no member 'as'".
- A type can't convert to itself, "Cannot convert 'Text' to itself", declare two conversions between the same types, "Conversion to 'u16' with 'self' is declared more than once in 'Text'", or declare both an `as` and a [`new`](new.md) conversion to one target: "Cannot declare both 'as' and 'new' conversions to 'u32'".
- Where the language already converts between two types, no type can declare a conversion between them: "Conversion to 'i32' is built in", "Conversion from 'i32' is built in". That covers two number types, and an enum without payloads and an integer type.
- When `Name` has both a constructor and an `as` that take the same type, `Name(value)` calls the constructor. The `as` then runs only implicitly, and `Name(value)` inside it doesn't call itself.
- When the source type has an `as` to the target and the target has an `as` or a constructor from the source, neither wins: "Conversion from 'Source' to 'Name' is ambiguous", "Conversion to 'Label' is ambiguous". Several `as` conversions out of one type can leave an operator with more than one way to go: "Operation '-' on 'Wide' is ambiguous".
- A conversion whose body converts its own parameter to its own target again would call itself forever. The `SelfConversion` lint reports it, a warning by default: "Conversion 'as' calls itself".
- An `as` doesn't meet a `T: new(Source)` constraint; a constructor or a `new` conversion does.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Id: rec
{
	value: i32

	as: op(self) -> i32 => self.value
}

Arg: enum
{
	int(value: i64)
	flag(value: bool)

	as: op(value: i64) -> Arg => int(value)
	as: op(value: bool) -> Arg => flag(value)
}

log: fun(arg: Arg) => match arg
{
	int(val n) => printf("int %lld\n", n)
	flag(val b) => printf("flag %d\n", i32(b))
}

main: fun
{
	val id = Id(4)
	val plain: i32 = id
	printf("%d %d\n", plain, id + 1)
	log(5)
	log(true)
	val wide: i64 = 7
	log(wide)
}
```

```output
4 5
int 5
flag 1
int 7
```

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

## See also

- [Declaring conversions](../conversions.md#declaring-conversions) in the guide
- [Conversions](conversions.md), [`new`](new.md)
- [Lints](project-settings.md#lints) in project settings
