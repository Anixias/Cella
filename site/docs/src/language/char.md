# `char`

A `char` is one Unicode character, stored as its code point.

## Forms

```forms
'a'
'\n'
'é'
'a'u8
```

## Rules

- A `char` takes 4 bytes, aligned to 4. It holds a code point from U+0000 to U+10FFFF, other than the surrogates U+D800 to U+DFFF.
- The default is the character with code 0: `char()` gives it, and a `var` declared without a value starts with it. `char`s can be copied.
- A literal holds exactly one character, or one escape sequence, in single quotes: "Invalid character literal". An integer type suffix makes it an integer holding the code point, as in `'a'u8`, and the code point must fit: "'€' doesn't fit in 'u8'". [Literals](literals.md) has the escape sequences.
- Adding an integer to a `char`, or subtracting one from it, gives a `char`, and so do `+=` and `-=`. Subtracting two `char`s gives the distance between them as an `i32`.
- `char`s compare by code point, with `==`, `!=`, `<`, `<=`, `>` and `>=`. A `for` loop can walk a range of them, as in `'a'..='z'`.
- A `char` isn't an integer: other arithmetic, the bitwise operators and mixing it with an integer in a comparison are errors, such as "No operation defined for '+' between 'char' and 'char'" and "No operation defined for '==' between 'u8' and 'char'".
- A step past U+10FFFF or into the surrogates is checked like integer overflow: with constants it's an error, "Addition overflows 'char'", and at run time it stops the program with "char overflow" when overflow checks are on.
- `u32(c)` and the other integer conversions give the code point, and `char(n)` turns an integer into a `char`. Neither happens on its own: "Cannot convert type 'char' to 'u32'". Both are checked: a code point that doesn't fit, or an integer that isn't a valid `char`, is an error for a constant, "'55296' doesn't fit in 'char'", and stops the program with "conversion overflow" at run time when overflow checks are on.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
rotate: fun(letter: char, by: i32) -> char
{
	if letter < 'a' || letter > 'z'
		ret letter

	ret 'a' + (letter - 'a' + by) % 26
}

toChar: fun(code: u32) -> char => char(code)

main: fun
{
	for letter in 'w'..='z'
		printf("%c", rotate(letter, 3))

	printf(" %c\n", rotate('!', 3))
	val euro = '€'
	printf("%u %u %zu\n", u32(euro), '€'u16, sizeOf(euro))
	printf("%d %c\n", 'z' - 'a', toChar(66))
	printf("%c\n", toChar(0xD800))
}
```

```output
zabc !
8364 8364 4
25 B
Panic at main.ce:16:35: conversion overflow
```

## See also

- [`char`](../text.md#char) in the guide
- [Integers](integers.md), [`str` and `cstr`](str.md)
- [Literals](literals.md), [Conversions](conversions.md), [`for`](for.md)
