# Templates

A string literal with holes in braces is either a template, which hands its pieces and values to a function that writes them out, or a constant string that the compiler joins.

## Forms

```forms
"text {expression} text"
"text {expression:spec} text"
"\{ text }"
```

## Rules

- A `{` in a string starts a hole: an expression, up to its matching `}`. The hole must hold an expression and close in the same string: "Expected an expression after '{'", "Expected an expression", "Expected '}' to close this '{'".
- A literal `{` is written `\{`. A `}` on its own is ordinary text, and `\}` is accepted too.
- A hole may end in a spec: a `:` and any text up to the closing brace, spaces included. Escape sequences work in it, so `\}` puts a brace in a spec. A hole without `:`, or with nothing after it, has an empty spec.
- Where an [`fstr[K]`](fstr.md) is expected, the string is a template. Every hole's value must implement the trait `K`: "'Point' doesn't implement 'Display'". Holes are evaluated left to right when the template is made, before the receiving function runs, and that function reads the template through `holes`, `piece`, `spec` and `value`.
- A string without holes and a `str` value also become templates, with no holes. Nothing else does: "Cannot convert type 'cstr' to 'fstr[Display]'".
- When a function has overloads for `str` and for a template, a string without holes goes to the `str` one, and a string with holes to the template, even when its holes are constants.
- A template holds pointers to its holes' values, not the values. A value computed in a hole, such as a call's result, is kept until the end of the block. A template with holes can't outlive the function that made it: "Cannot return templates with holes", and a constructor can't keep one in `self`: "Cannot keep templates with holes".
- Where no template is expected, a string with holes is a constant string. Each hole must hold a constant string: a literal, a `str` or `cstr` constant, `nameOf`, `+` of constant strings or another string with holes. The compiler joins the pieces into a literal usable as a `str` or a `cstr`. Other holes are errors: "'i32' is not a string", "'name' isn't a constant", "Cannot use format specs in constant strings".
- A string with holes can't take a suffix: "Cannot use 'u8' on interpolated strings".

## Specs in the standard library

The language passes a spec on as text, and the receiving code decides what it means. The standard library's `print`, `printLine` and `format` read a spec as `[[fill]arrow width][+][#][kind[digits]]`, as in `{price:>10f2}` or `{mask:x8}`, and ignore a spec that doesn't fit that shape:

| Part | Meaning |
| --- | --- |
| `<`, `>`, `^` and a width | Pads the text to the width, aligned left, right or centered. The arrow and the width go together. |
| a character before the arrow | Pads with it instead of spaces: `*^9`. |
| `+` | Shows a `+` on numbers that aren't negative. |
| `#` | Adds `0x`, `0X`, `0b` or `0o` before hexadecimal, binary or octal digits. |
| `d` and digits | Writes an integer in decimal, padded with zeros to at least that many digits. |
| `x`, `X`, `b`, `o` and digits | Writes an integer in hexadecimal, lowercase or uppercase, in binary or in octal, padded with zeros to at least that many digits. |
| `f` and digits | Writes a number with that many digits after the point, or as many as it needs without digits. |
| `e`, `E` and digits | Writes a number with an exponent, `e` or `E`, and that many digits after the point. |

## Example

```celvi
~ mod example
~
use std.io.printLine

title: const str = "Celvi"
banner: const str = "{title} \{v1}"

main: fun
{
	printLine(banner)
	val price = 3.14159
	val mask = 255
	printLine("{title} costs {price:f2}, [{price:>10f2}]")
	printLine("{mask:x8} {mask:#X} {mask:*^9} {mask:+}")
}
```

```output
Celvi {v1}
Celvi costs 3.14, [      3.14]
000000ff 0XFF ***255*** +255
```

## See also

- [String templates](../templates.md) in the guide
- [Interpolated strings](../text.md#interpolated-strings) and [Braces in strings](../text.md#braces-in-strings) in the guide
- [`fstr`](fstr.md), [`str` and `cstr`](str.md), [Literals](literals.md)
