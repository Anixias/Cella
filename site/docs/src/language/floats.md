# Floats

`f32` and `f64` are IEEE 754 single and double precision floating-point numbers, like C's `float` and `double`.

## Forms

```forms
f32   f64
```

Literals:

```forms
1.5   1.5e3   2.5E-3   1e10   0.5f32   2f64
```

## Rules

- An `f32` takes 4 bytes and an `f64` 8, and each is aligned to its size.
- The default is `0.0`: `f64()` gives it, and a `var` declared without a value starts with it. Floats can be copied.
- A float literal has a decimal point with digits on both sides, an exponent, or both. It takes the float type that's expected, and is an `f64` when nothing decides. A fraction rounds to the nearest value of the type, but an integer literal used as a float must be exact: "'16777217' can't be represented exactly in 'f32'". The suffixes `f32` and `f64` work on integer and float literals. [Literals](literals.md) has the full syntax.
- `+`, `-`, `*`, `/` and `%` do arithmetic, and `-` and `+` also work as prefix operators. `%` gives the remainder of a division truncated toward zero. There are no bitwise, shift or wrapping operators: "No operation defined for '&' between 'f64' and 'integer literal'".
- Arithmetic follows IEEE 754 and is never checked: dividing by zero gives an infinity or a NaN, and a result too large for the type becomes an infinity.
- An `f32` and an `f64` meet as `f64`s. A float meets an integer in the float type that holds every value of the integer exactly, so an `f32` and an `i32` meet as `f64`s. With a 64-bit or wider integer, `isize` or `usize`, there's none: "No operation defined for '*' between 'i64' and 'f64'".
- `==`, `!=`, `<`, `<=`, `>` and `>=` compare floats with each other and with integers where they could be added. A NaN is unequal to everything, itself included, and every ordering with one is false. `-0.0 == 0.0`.
- `f32` converts to `f64` on its own, as do `i8`, `i16`, `u8` and `u16` to `f32`, and those, `i32` and `u32` to `f64`. `f64` to `f32` is written `f32(x)`: it rounds to the nearest value, and one too large becomes an infinity. A constant that doesn't fit is an error: "'1e39' doesn't fit in 'f32'".
- `i32(x)` and the other integer conversions cut off the fraction, toward zero. With overflow checks on, a value out of the integer's range stops the program with "conversion overflow"; with them off, it becomes the type's smallest or largest value, and a NaN becomes 0. Nothing converts between floats and `bool`: "No constructor for 'f64' accepts argument of type 'bool'".
- The standard library gives `f32` and `f64` constants such as `nan`, `posInf`, `negInf` and `epsilon`, and functions such as `isNan` and `round`, as in `f64.isNan(x)`.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	val half: f32 = 0.5
	val scaled = half * 3
	val count: i32 = 7
	printf("%.2f %zu %.2f\n", scaled, sizeOf(scaled), count / 2.0)

	val zero = 0.0
	val nan = zero / zero
	printf("%f %d %d %d\n", 1.0 / zero, nan == nan, nan < 1.0, f64.isNan(nan))
	printf("%d %d %.1f\n", i32(2.9), i32(-2.9), -7.5 % 2.0)
}
```

```output
1.50 4 3.50
inf 0 0 1
2 -2 -1.5
```

## See also

- [Floating-point types](../numbers.md#floating-point-types) in the guide
- [Integers](integers.md)
- [Literals](literals.md), [Operators and precedence](operators.md), [Conversions](conversions.md)
- [Float](celvi-std:std/num/Float) in the standard library
