# Literals

A literal writes a value directly in the source: a number, a `bool`, a character, a string, an array or `null`.

## Forms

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

Escape sequences, in character and string literals:

```text
\n  \r  \t  \0  \\  \'  \"  \a  \b  \f  \v
\xHH  \oNNN  \uXXXX  \UXXXXXXXX
\{  \}
```

## Rules

- An integer is decimal, or hexadecimal after `0x`, binary after `0b` or octal after `0o`; `0X`, `0B` and `0O` work too. Leading zeros don't make it octal: `010` is ten. `_` among the digits is ignored.
- A float has a `.` with digits on both sides, an exponent (`e` or `E`, then an optional sign and digits), or both: "Expected a digit after '.'", "Expected a digit before '.'", "Expected exponent digits".
- A wrong digit or a missing one is an error: "Invalid digit '2' in binary literal", "Expected hex digits". Letters after a literal that aren't a suffix: "Invalid suffix 'q'".
- `-` is an operator, so `-0x10` is the negation of `0x10`. A negated literal must fit as a whole, so `-128i8` is fine.
- A suffix names the type: any integer type after an integer, and `f32` or `f64` after an integer or a float, as in `2f32`. In a hexadecimal literal those letters are digits: `0x10f32` is 69426. The value must fit: "'300' doesn't fit in 'u8'". A float takes no integer suffix: "Cannot use 'i32' on float literals". A [conversion](conversions.md) such as `i64(5)` fixes the type the same way, and the result converts only where an `i64` does: "Cannot convert type 'i64' to 'i32'".
- A bare `u` suffix makes an unsigned literal of no fixed width. It becomes whatever unsigned type it's used as, and on its own a `u32`, or a `u64` or `u128` when the value needs one. It never becomes a signed or float type: "Cannot convert type 'unsigned integer literal' to 'i32'".
- A number without a suffix takes the type that its use expects, such as a typed declaration, a parameter or a result, and must fit it: "'3000000000' doesn't fit in 'i32'". An integer that becomes a float must be exact: "'16777217' can't be represented exactly in 'f32'". A float with a fraction rounds, so `0.1` is fine as an `f32`.
- Where nothing decides, an integer is an `i32`, or an `i64` or `i128` when its value needs one, and a float is an `f64`. Larger values are errors: "Integer literal too large to fit any type", "Float literal too large to fit any type". A float too small to represent becomes zero.
- A local declared from a literal, such as `var count = 5`, takes its type from how the function uses it. Next to an operand that has a type, a literal takes that type when it fits; [Integers](integers.md) covers arithmetic on literals.
- `true` and `false` are the two `bool` values.
- A character literal is one character or one escape in single quotes, and is a `char`. Anything else is "Invalid character literal". An integer suffix makes it an integer holding the code point, `'a'u8`, which must fit: "'€' doesn't fit in 'u8'". Other suffixes: "Cannot use 'f32' on char literals".
- `\xHH` takes exactly two hex digits up to `7F`, and `\oNNN` exactly three octal digits up to `177`. `\uXXXX` and `\UXXXXXXXX` take four and eight hex digits naming any `char`, surrogates excluded. `\0` is always the zero character, so `"\012"` is a zero followed by `1` and `2`. `\{` and `\}` exist only in strings. Any other escape: "Invalid escape sequence in string literal".
- A string literal has no type of its own: it becomes a `str` or a `cstr` where it's used, and a `str` where nothing decides. As a `cstr`, its bytes are followed by a zero. It must end on the line it starts on: "Unterminated string literal". Two literals side by side don't join; `+` joins constant strings.
- The suffix `u8`, `u16` or `u32` turns a string into an array of its UTF-8 bytes, UTF-16 code units or code points, with no zero at the end: `"GIF89a"u8` is an `array[u8, 6]`. Other suffixes: "Cannot use 'i32' on string literals".
- A `{` in a string starts a hole, which makes it an interpolated string. Outside a [template](templates.md), every hole must hold a constant string, and the result is a string literal. It takes no suffix: "Cannot use 'u8' on interpolated strings". A literal brace is `\{`.
- An array literal is an `array[T, N]` of its elements, where `T` is a type every element converts to: "The elements of this array have incompatible types: 'i32', 'str'". An expected type gives the elements their type, and the counts must match: "Cannot convert type 'array[u8, 2]' to 'array[u8, 4]'". `[]` needs an expected type: "Cannot infer the type of '[]'".
- `null` is the pointer that points nowhere. It converts to every pointer type and to `cstr`. A local declared from `null` takes its type from its uses, and is an untyped `ptr` when nothing decides.
- [`undef`](undef.md) is allowed only as a variable's initial value, and leaves it uninitialized: "Cannot use 'undef' outside variable initializers".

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
	val mask = 0xFF
	val flags = 0b1010_0101
	val big = 1_000_000u64
	val ratio = 2.5e-1
	val byte: u8 = 200
	printf("%d %d %llu %.2f %d %d\n", mask, flags, big, ratio, byte, 010)

	val letter = 'é'
	val bytes = "hé"u8
	val quoted: cstr = "say \"hi\" \{ok}"
	printf("%u %zu %d %s\n", u32(letter), bytes.length, bytes[1], quoted)

	val primes = [2, 3, 5]
	val nothing: ptr[i32] = null
	printf("%zu %d %d\n", sizeOf(primes), primes[2], nothing == null)
}
```

```output
255 165 1000000 0.25 200 10
233 3 195 say "hi" {ok}
12 5 1
```

```celvi error
~ mod example
~
main: fun
{
	val a = 0b102
	val b = 300u8
	val c = 1.
	val d = 'ab'
	val e = "\q"
}
```

```errors
Invalid digit '2' in binary literal
'300' doesn't fit in 'u8'
Expected a digit after '.'
Invalid character literal
Invalid escape sequence in string literal
```

## See also

- [Literals](../lexical-structure.md#literals) in the guide
- [Integers](integers.md), [Floats](floats.md), [`bool`](bool.md), [`char`](char.md), [`str` and `cstr`](str.md), [`array`](array.md)
- [Templates](templates.md), [`undef`](undef.md)
- [Integer literals](../numbers.md#integer-literals), [Escape sequences](../text.md#escape-sequences) and [String literals](../text.md#string-literals) in the guide
