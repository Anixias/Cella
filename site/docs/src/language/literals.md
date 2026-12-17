# Literals

A literal writes a value directly in the source. Numbers, `bool` values, characters, strings, arrays, and `null` have literals.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val name = "Celvi"
	val mask = 0xFF
	val flags = 0b1010_0101
	val ratio = 2.5e-1
	val letter = 'a'
	val primes = [2, 3, 5]
	printLine("{name} {mask} {flags} {ratio} {letter} {primes[2]}")
}
```

```output
Celvi 255 165 0.25 a 5
```

## Syntax

```forms
42   1_000_000   0xFF   0b1010_0101   0o755   300u16   4usize   5u
1.5   1e10   2.5E-3   1_000.000_5   0.5f32   2f64
true   false
'a'   'é'   '\n'   'a'u8
"text"   "tab\there"   "GIF89a"u8   "{title} v{version}"
[1, 2, 3]   []
null
undef   undef[Type]
```

Character and string literals take these escape sequences.

```text
\n  \r  \t  \0  \\  \'  \"  \a  \b  \f  \v
\xHH  \oNNN  \uXXXX  \UXXXXXXXX
\{  \}
```

## Integers

An integer is decimal, or hexadecimal after `0x`, binary after `0b`, or octal after `0o`. `0X`, `0B`, and `0O` work too. Leading zeros do not make it octal, so `010` is ten. `_` among the digits is ignored.

A wrong digit or a missing one is an error, and so are letters after a literal that are not a suffix.

`-` is an operator, so `-0x10` is the negation of `0x10`. A negated literal must fit as a whole, so `-128i8` is allowed.

## Floats

A float has a `.` with digits on both sides, an exponent, or both. An exponent is `e` or `E`, then an optional sign and digits.

## Suffixes

A suffix names the type. Any integer type can follow an integer, and `f32` or `f64` can follow an integer or a float, as in `2f32`. In a hexadecimal literal those letters are digits, so `0x10f32` is 69426. The value must fit the type, and a float takes no integer suffix.

A [conversion](conversions.md) such as `i64(5)` fixes the type the same way. The result converts only where an `i64` does.

A bare `u` suffix makes an unsigned literal of no fixed width. It becomes whatever unsigned type it is used as. On its own it is a `u32`, or a `u64` or `u128` when the value needs one. It never becomes a signed or float type.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val wide = 300u16
	val half = 0.5f32
	val hex = 0x10f32
	val count: u8 = 5u
	printLine("{wide} {half} {hex} {count}")
}
```

```output
300 0.5 69426 5
```

## Types without a suffix

A number without a suffix takes the type that its use expects, such as a typed declaration, a parameter, or a result, and must fit it. An integer that becomes a float must be exact. A float with a fraction rounds, so `0.1` is allowed as an `f32`.

Where nothing decides, an integer is an `i32`, or an `i64` or `i128` when its value needs one, and a float is an `f64`. Larger values are errors. A float too small to represent becomes zero.

A local declared from a literal, such as `var count = 5`, takes its type from how the function uses it. Next to an operand that has a type, a literal takes that type when it fits. [Integers](integers.md) covers arithmetic on literals.

## Characters

A character literal is one character or one escape in single quotes, and is a `char`. An integer suffix makes it an integer holding the code point, as in `'a'u8`, and the code point must fit. Other suffixes are errors.

## Escape sequences

`\xHH` takes exactly two hex digits, up to `7F`. `\oNNN` takes exactly three octal digits, up to `177`. `\uXXXX` and `\UXXXXXXXX` take four and eight hex digits naming any `char`, surrogates excluded.

`\0` is always the zero character, so `"\012"` is a zero followed by `1` and `2`. `\{` and `\}` exist only in strings. Any other escape is an error.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val code = 'a'u8
	val digits = "\012"u8
	val quoted = "say \"hi\" \{ok}"
	printLine("{code} {digits[0]} {digits[1]} {digits.length}")
	printLine(quoted)
}
```

```output
97 0 49 3
say "hi" {ok}
```

## Strings

A string literal has no type of its own. It becomes a `str` or a `cstr` where it is used, and a `str` where nothing decides. As a `cstr`, its bytes are followed by a zero.

A string literal must end on the line it starts on. Two literals side by side do not join, and `+` joins constant strings.

The suffix `u8`, `u16`, or `u32` turns a string into an array of its UTF-8 bytes, UTF-16 code units, or code points, with no zero at the end. `"GIF89a"u8` is an `array[u8, 6]`.

A `{` in a string starts a hole, which makes it an interpolated string. Outside a [template](templates.md), every hole must hold a constant string, and the result is a string literal. An interpolated string takes no suffix. A literal brace is `\{`.

```celvi
~ mod example
~
~ use std.io.printLine
~
name: const str = "Celvi"

main: fun
{
	val title = "{name} docs"
	val joined = "Cel" + "vi"
	val bytes = "hé"u8
	printLine(title)
	printLine("{joined} {bytes.length} {bytes[1]}")
}
```

```output
Celvi docs
Celvi 3 195
```

## Arrays

An array literal is an `array[T, N]` of its elements, where `T` is a type every element converts to. An expected type gives the elements their type, and the counts must match. `[]` needs an expected type.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val primes = [2, 3, 5]
	val bytes: array[u8, 4] = [1, 2, 3, 4]
	val none: array[i32, 0] = []
	printLine("{sizeOf(primes)} {sizeOf(bytes)} {none.length}")
}
```

```output
12 4 0
```

## `bool`, `null`, and `undef`

`true` and `false` are the two `bool` values.

`null` is the pointer that points nowhere. It converts to every pointer type and to `cstr`. A local declared from `null` takes its type from its uses, and is an untyped `ptr` when nothing decides.

[`undef`](undef.md) is allowed only as a variable's initial value, and leaves it uninitialized.

## Diagnostics

| Message | Cause |
| --- | --- |
| Invalid digit '2' in binary literal | A digit does not belong to the literal's base. |
| Expected hex digits | `0x` has no digits after it. |
| Invalid suffix 'q' | Letters after a literal are not a suffix. |
| Expected a digit after '.' | A `.` in a float has no digit after it. |
| Expected a digit before '.' | A `.` in a float has no digit before it. |
| Expected exponent digits | An exponent has no digits. |
| '300' doesn't fit in 'u8' | A literal does not fit the type its suffix names. |
| Cannot use 'i32' on float literals | A float has an integer suffix. |
| Cannot convert type 'i64' to 'i32' | A literal fixed as an `i64` is used where an `i64` does not convert. |
| Cannot convert type 'unsigned integer literal' to 'i32' | A `u` literal is used as a signed or float type. |
| '3000000000' doesn't fit in 'i32' | A number does not fit the type its use expects. |
| '16777217' can't be represented exactly in 'f32' | An integer that becomes a float is not exact. |
| Integer literal too large to fit any type | An integer is too large for `i128` where nothing decides its type. |
| Float literal too large to fit any type | A float is too large for `f64`. |
| Invalid character literal | Single quotes hold something other than one character or one known escape. |
| '€' doesn't fit in 'u8' | A character's code point does not fit its integer suffix. |
| Cannot use 'f32' on char literals | A character literal has a suffix that is not an integer type. |
| Invalid escape sequence in string literal | A string literal has an escape that does not exist. |
| Unterminated string literal | A string literal does not end on the line it starts on. |
| Cannot use 'i32' on string literals | A string has a suffix other than `u8`, `u16`, or `u32`. |
| Cannot use 'u8' on interpolated strings | An interpolated string has a suffix. |
| The elements of this array have incompatible types: 'i32', 'str' | No type converts every element of an array literal. |
| Cannot convert type 'array[u8, 2]' to 'array[u8, 4]' | An array literal's count differs from the expected type's. |
| Cannot infer the type of '[]' | `[]` has no expected type. |
| Cannot use 'undef' outside variable initializers | `undef` is used other than as a variable's initial value. |

## See also

- [Literals](../lexical-structure.md#literals) in the guide
- [Integers](integers.md), [Floats](floats.md), [`bool`](bool.md), [`char`](char.md), [`str` and `cstr`](str.md), [`array`](array.md)
- [Templates](templates.md), [`undef`](undef.md)
- [Integer literals](../numbers.md#integer-literals), [Escape sequences](../text.md#escape-sequences) and [String literals](../text.md#string-literals) in the guide
