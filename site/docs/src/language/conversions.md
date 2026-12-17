# Conversions

A conversion turns a value of one type into a value of another. It happens on its own where nothing can be lost, and is written as `Type(value)` otherwise.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val count: i32 = 17
	val wide: i64 = count
	val half = i32(2.9)
	printLine("{wide} {half} {u32('a')}")
}
```

```output
17 2 97
```

## Syntax

```forms
Type(value)
```

## Conversions on their own

A conversion happens on its own wherever a value is used as another type: a declaration with a type, an assignment, an argument, a returned value, or an operand. Among the built-in types, only conversions that never lose anything happen this way.

| From | To |
| --- | --- |
| a number | a numeric type that holds every value of its type exactly, such as `i32` to `i64`, `u8` to `i16`, `u32` to `usize`, or `i32` to `f64` |
| `ptr[T]` | `imm[T]`, `ptr`, and `imm` |
| `imm[T]` and `ptr` | `imm` |
| a pointer to an array | a pointer to its first element |
| `cstr` | `imm`, `imm[u8]`, and `imm[i8]` |
| a pointer to a value | a trait object of a trait its type implements, such as `imm[Square]` to `dyn[Shape]` |
| `dyn[mut K]` | `dyn[K]`, `ptr`, and `imm` |
| `dyn[K]` | `imm` |
| a trait object | a trait object of a trait it requires |
| `null` | any pointer |
| an `ext fun` | the matching `fun` |
| `str` | a [template](templates.md) |

[`dyn`](dyn.md) covers the trait object conversions.

## Types, not values

Whether a value converts on its own depends on its type only, never on the value it holds. A constant of type `i32` does not become a `usize`, even when it would fit.

Literals are the exception. A literal has no type until it is used, and takes the expected one when its value fits. A character literal is a `char`, not a number.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val limit: i32 = 3
	val size: usize = 3
	val small: u8 = 200
	val ratio: f64 = small
	printLine("{usize(limit) + size} {ratio:f1}")
}
```

```output
6 200.0
```

## Written conversions

Everything else among the built-in types is written `Type(value)`.

| From | To |
| --- | --- |
| a number | any other numeric type. A float becomes an integer by dropping its fraction. |
| `bool` | an integer, as 0 or 1 |
| `char` | an integer, and back |
| an enum without payloads | an integer, and back |
| a pointer | another pointer type, `imm[T]` to `ptr[T]` included |
| `cstr` | `ptr`, `ptr[u8]`, and `ptr[i8]` |
| `ptr` | `cstr` |

Nothing converts to `bool`.

A written conversion that can lose information is checked. A constant that does not fit is an error. Other values are checked when the program runs, with overflow checks on.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val count: i32 = 17
	printLine("{i32(true)} {char(count + 80)} {u8(count * 10)}")
}
```

```output
1 a 170
```

## Declared conversions

Types declare their own conversions: [`as`](as.md) for ones that happen on their own, and [`new`](new.md) for ones that must be written. For `Type(value)`, a constructor of `Type` that takes the value comes before an `as`.

A value converts at most once. Conversions never chain, so a value whose type needs two steps to reach the expected one does not convert, on its own or written.

```celvi
~ mod example
~
~ use std.io.printLine
~
Celsius: rec
{
	degrees: f64

	as: op(value: f64) -> Celsius => Celsius(value)
}

show: fun(temperature: Celsius) => printLine("{temperature.degrees:f1} C")

main: fun
{
	val count: i32 = 17
	show(21.5)
	show(f64(count))
}
```

```output
21.5 C
17.0 C
```

## Overloads

An overload that takes the argument's own type wins over one that needs a conversion. A type parameter is inferred from the argument's own type.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot convert type 'i32' to 'usize' | A value's type does not convert on its own to the expected type, whatever the value. |
| '300' doesn't fit in 'u8' | A literal or a constant does not fit the type it converts to. |
| Cannot convert type 'float literal' to 'i32' | A float literal is used where an integer is expected. |
| No constructor for 'bool' accepts argument of type 'integer literal' | A value is converted to `bool`. |
| conversion overflow | A written conversion's value does not fit, with overflow checks on. This panic stops the program. |
| Cannot convert type 'i32' to 'Arg' | A value needs two conversions to reach the expected type. |
| Cannot convert type 'Id' to 'i64' | A value is used as a type it has no conversion to. |
| No constructor for 'i64' accepts argument of type 'Id' | A written conversion has no conversion to use. |
| Conversion from 'Source' to 'Name' is ambiguous | The two types both declare a conversion between them. |

## See also

- [Conversions](../conversions.md) in the guide
- [Implicit numeric conversions](../numbers.md#implicit-numeric-conversions) in the guide
- [`as`](as.md), [`new`](new.md), [Integers](integers.md), [Floats](floats.md), [`ptr` and `imm`](ptr.md)
