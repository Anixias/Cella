# Floats

`f32` and `f64` are IEEE 754 single and double precision floating-point numbers, like C's `float` and `double`.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val half: f32 = 0.5
	val scaled = half * 3
	val count: i32 = 7
	printLine("{scaled:f2} {sizeOf(scaled)} {count / 2.0:f2}")
}
```

```output
1.50 4 3.50
```

## Syntax

```forms
f32   f64
```

```forms
1.5   1.5e3   2.5E-3   1e10   0.5f32   2f64
```

## Representation

An `f32` takes 4 bytes and an `f64` 8, and each is aligned to its size.

The default is `0.0`. `f64()` gives it, and a `var` declared without a value starts with it. Floats copy.

## Literals

A float literal has a decimal point with digits on both sides, an exponent, or both. It takes the float type that is expected, and is an `f64` when nothing decides. The suffixes `f32` and `f64` work on integer and float literals.

A fraction rounds to the nearest value of the type, but an integer literal used as a float must be exact. [Literals](literals.md) has the full syntax.

## Arithmetic

`+`, `-`, `*`, `/`, and `%` do arithmetic, and `-` and `+` also work as prefix operators. `%` gives the remainder of a division truncated toward zero. There are no bitwise, shift, or wrapping operators.

Arithmetic follows IEEE 754 and is never checked. Dividing by zero gives an infinity or a NaN, and a result too large for the type becomes an infinity.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val zero = 0.0
	printLine("{1.0 / zero} {-1.0 / zero} {-7.5 % 2.0}")
}
```

```output
inf -inf -1.5
```

An `f32` and an `f64` meet as `f64`s. A float meets an integer in the float type that holds every value of the integer exactly, so an `f32` and an `i32` meet as `f64`s. With a 64-bit or wider integer, `isize`, or `usize`, there is no such type.

## Comparison

`==`, `!=`, `<`, `<=`, `>`, and `>=` compare floats with each other, and with integers where they could be added. A NaN is unequal to everything, itself included, and every ordering with one is false. `-0.0 == 0.0`.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val zero = 0.0
	val nan = zero / zero
	printLine("{nan == nan} {nan < 1.0} {f64.isNan(nan)} {-0.0 == 0.0}")
}
```

```output
false false true true
```

## Conversions

`f32` converts to `f64` on its own, as do `i8`, `i16`, `u8`, and `u16` to `f32`, and those, `i32`, and `u32` to `f64`.

`f64` to `f32` is written `f32(x)`. It rounds to the nearest value, and a value too large becomes an infinity. A constant that does not fit is an error.

`i32(x)` and the other integer conversions cut off the fraction, toward zero. With overflow checks on, a value out of the integer's range stops the program. With them off, it becomes the type's smallest or largest value, and a NaN becomes 0.

Nothing converts between floats and `bool`.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val precise = 2.9
	val single = f32(precise)
	printLine("{i32(precise)} {i32(-precise)} {sizeOf(single)}")
}
```

```output
2 -2 4
```

## Constants and functions

The standard library gives `f32` and `f64` constants such as `nan`, `posInf`, `negInf`, and `epsilon`, and functions such as `isNan` and `round`, as in `f64.isNan(x)`.

## Diagnostics

| Message | Cause |
| --- | --- |
| '16777217' can't be represented exactly in 'f32' | An integer literal used as a float has no exact value in its type. |
| No operation defined for '&' between 'f64' and 'integer literal' | A bitwise, shift, or wrapping operator is used on a float. |
| No operation defined for '*' between 'i64' and 'f64' | A float meets an integer that no float type holds exactly. |
| '1e39' doesn't fit in 'f32' | A constant converted to `f32` does not fit. |
| conversion overflow | A float converted at run time is out of the integer's range, with overflow checks on. This panic stops the program. |
| No constructor for 'f64' accepts argument of type 'bool' | A `bool` is converted to a float. |

## See also

- [Floating-point types](../numbers.md#floating-point-types) in the guide
- [Integers](integers.md)
- [Literals](literals.md), [Operators and precedence](operators.md), [Conversions](conversions.md)
- [Float](celvi-std:std/num/Float) in the standard library
