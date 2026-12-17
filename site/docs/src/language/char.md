# `char`

A `char` is one Unicode character, stored as its code point.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val letter = 'c'
	val next = letter + 1
	printLine("{letter}{next} {u32(letter)} {next - 'a'}")
}
```

```output
cd 99 3
```

## Syntax

```forms
'a'
'\n'
'é'
'a'u8
```

## Representation

A `char` takes 4 bytes, aligned to 4. It holds a code point from U+0000 to U+10FFFF, other than the surrogates U+D800 to U+DFFF. It copies.

The default is the character with code 0. `char()` gives it, and a `var` declared without a value starts with it.

## Literals

A literal holds exactly one character, or one escape sequence, in single quotes. [Literals](literals.md) has the escape sequences.

An integer type suffix makes the literal an integer holding the code point, as in `'a'u8`. The code point must fit that type.

## Arithmetic and comparison

Adding an integer to a `char`, or subtracting one from it, gives a `char`, and so do `+=` and `-=`. Subtracting two `char`s gives the distance between them as an `i32`.

`char`s compare by code point with `==`, `!=`, `<`, `<=`, `>`, and `>=`. A [`for`](for.md) loop can walk a range of them, as in `'a'..='z'`.

```celvi
~ mod example
~
~ use std.io.print
~ use std.io.printLine
~
rotate: fun(letter: char, by: i32) -> char
{
	if letter < 'a' || letter > 'z'
		ret letter

	ret 'a' + (letter - 'a' + by) % 26
}

main: fun
{
	for letter in 'w'..='z'
		print("{rotate(letter, 3)}")

	printLine(" {rotate('!', 3)}")
}
```

```output
zabc !
```

A `char` is not an integer. Other arithmetic, the bitwise operators, and comparing a `char` with an integer are errors.

## Overflow

A step past U+10FFFF or into the surrogates is checked like integer overflow. With constants it is an error. At run time it stops the program when overflow checks are on.

## Conversions

`u32(c)` and the other integer conversions give the code point, and `char(n)` turns an integer into a `char`. Neither happens on its own.

Both are checked. A code point that does not fit the integer type, or an integer that is not a valid `char`, is an error for a constant. At run time it stops the program when overflow checks are on.

```celvi
~ mod example
~
~ use std.io.printLine
~
toChar: fun(code: u32) -> char => char(code)

main: fun
{
	val euro = '€'
	printLine("{u32(euro)} {'€'u16} {sizeOf(euro)} {toChar(66)}")
	printLine("{toChar(0xD800)}")
}
```

```output
8364 8364 4 B
Panic at main.ce:5:35: conversion overflow
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Invalid character literal | A literal does not hold exactly one character or escape sequence. |
| '€' doesn't fit in 'u8' | A literal's code point does not fit its integer suffix. |
| No operation defined for '+' between 'char' and 'char' | An operation `char` does not have is used, such as adding two `char`s. |
| No operation defined for '==' between 'u8' and 'char' | A `char` is compared with an integer. |
| Addition overflows 'char' | A constant step goes past U+10FFFF or into the surrogates. |
| char overflow | A step goes past U+10FFFF or into the surrogates at run time. This panic stops the program. |
| Cannot convert type 'char' to 'u32' | A `char` is used as an integer without a conversion. |
| '55296' doesn't fit in 'char' | A constant conversion does not fit its target type. |
| conversion overflow | A conversion does not fit its target type at run time. This panic stops the program. |

## See also

- [`char`](../text.md#char) in the guide
- [Integers](integers.md), [`str` and `cstr`](str.md)
- [Literals](literals.md), [Conversions](conversions.md), [`for`](for.md)
