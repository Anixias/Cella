# Templates

A string literal with holes in braces is either a template or a constant string. A template hands its pieces and values to a function that writes them out, and the compiler joins a constant string's pieces itself.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val name = "Ada"
	val score = 92.456
	printLine("{name} scored {score:f1}")
}
```

```output
Ada scored 92.5
```

## Syntax

```forms
"text {expression} text"
"text {expression:spec} text"
"\{ text }"
```

## Holes

A `{` in a string starts a hole, which is an expression up to its matching `}`. The hole must hold an expression and close in the same string.

A literal `{` is written `\{`. A `}` on its own is ordinary text, and `\}` is accepted too.

A hole can end in a spec, which is a `:` and any text up to the closing brace, spaces included. Escape sequences work in it, so `\}` puts a brace in a spec. A hole without `:`, or with nothing after it, has an empty spec.

## Templates as arguments

Where an [`fstr[K]`](fstr.md) is expected, the string is a template. Every hole's value must implement the trait `K`.

Holes are evaluated left to right when the template is made, before the receiving function runs. That function reads the template through `holes`, `piece`, `spec`, and `value`.

A string without holes and a `str` value also become templates, with no holes. Nothing else does.

When a function has overloads for `str` and for a template, a string without holes goes to the `str` one. A string with holes goes to the template one, even when its holes are constants.

## Hole values

A template holds pointers to its holes' values, not the values. A value computed in a hole, such as a call's result, is kept until the end of the block.

A template with holes cannot outlive the function that made it, and a constructor cannot keep one in `self`.

## Constant strings

Where no template is expected, a string with holes is a constant string. Each hole must hold a constant string: a literal, a `str` or `cstr` constant, `nameOf`, `+` of constant strings, or another string with holes. The compiler joins the pieces into a literal usable as a `str` or a `cstr`.

A string with holes cannot take a suffix.

```celvi
~ mod example
~
~ use std.io.printLine
~
title: const str = "Celvi"
banner: const str = "{title} \{v1}"

main: fun
{
	printLine(banner)
}
```

```output
Celvi {v1}
```

## Specs in the standard library

The language passes a spec on as text, and the receiving code decides what it means. The standard library's `print`, `printLine`, and `format` read a spec as `[[fill]arrow width][+][#][kind[digits]]`, as in `{price:>10f2}` or `{mask:x8}`. They ignore a spec that does not fit that shape.

| Part | Meaning |
| --- | --- |
| `<`, `>`, or `^`, and a width | Pads the text to the width, aligned left, right, or centered. The arrow and the width go together. |
| a character before the arrow | Pads with it instead of spaces: `*^9`. |
| `+` | Shows a `+` on numbers that are not negative. |
| `#` | Adds `0x`, `0X`, `0b`, or `0o` before hexadecimal, binary, or octal digits. |
| `d` and digits | Writes an integer in decimal, padded with zeros to at least that many digits. |
| `x`, `X`, `b`, or `o`, and digits | Writes an integer in hexadecimal, lowercase or uppercase, in binary, or in octal, padded with zeros to at least that many digits. |
| `f` and digits | Writes a number with that many digits after the point, or as many as it needs without digits. |
| `e` or `E`, and digits | Writes a number with an exponent, `e` or `E`, and that many digits after the point. |

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val price = 3.14159
	val mask = 255
	printLine("{price:f2} [{price:>10f2}]")
	printLine("{mask:x8} {mask:#X} {mask:*^9} {mask:+}")
}
```

```output
3.14 [      3.14]
000000ff 0XFF ***255*** +255
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Expected an expression after '{' | A hole starts with something that cannot start an expression, such as `{%d}`. |
| Expected an expression | A hole is empty, or its expression is incomplete. |
| Expected '}' to close this '{' | A hole does not close in the same string. |
| 'Point' doesn't implement 'Display' | A hole's value does not implement the template's trait. |
| Cannot convert type 'cstr' to 'fstr[Display]' | A value other than a string literal or a `str` is used as a template. |
| Cannot return templates with holes | A function returns a template with holes. |
| Cannot keep templates with holes | A constructor keeps a template with holes in `self`. |
| 'i32' is not a string | A constant string's hole holds a value that is not a string. |
| 'name' isn't a constant | A constant string's hole holds a value that is not a constant. |
| Cannot use format specs in constant strings | A constant string's hole has a spec. |
| Cannot use 'u8' on interpolated strings | A string with holes has a suffix. |

## See also

- [String templates](../templates.md) in the guide
- [Interpolated strings](../text.md#interpolated-strings) and [Braces in strings](../text.md#braces-in-strings) in the guide
- [`fstr`](fstr.md), [`str` and `cstr`](str.md), [Literals](literals.md)
