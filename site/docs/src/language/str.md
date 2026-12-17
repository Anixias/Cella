# `str` and `cstr`

A `str` is a read-only view of UTF-8 text, a pointer and a length. A `cstr` is a pointer to zero-terminated text, the strings C uses.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val text = "hello world"
	val word = str(text.data + 6, 5)
	printLine("{word} {text.byteLength} {text[1]}")
}
```

```output
world 11 101
```

## Syntax

```forms
str
cstr
"text"
str(data, byteLength)
```

## `str`

A `str` takes 16 bytes, aligned to 8. It has two read-only properties: `data`, an `imm[u8]` to the first byte, and `byteLength`, a `usize`. The length counts bytes, not characters.

A `str` does not own its bytes, and nothing guarantees a zero byte after them. A copy shares the bytes. Only the pointer and the length are copied.

The default `str` is the empty string, all zero bytes: a null `data` and a `byteLength` of 0. `str()` gives it, and a `var` declared without a value starts with it.

`str(data, byteLength)` makes a `str` from an `imm[u8]` and a length, without checking that the bytes are UTF-8. Returning one built from a local's address is an error.

## Indexing

`text[i]` reads byte `i` of a `str` as a `u8`. The index is a `usize`, or an unsigned type that converts to one. It is checked against `byteLength`. A constant index on a literal is an error, and any other index past the end stops the program, unless the `BoundsChecks` setting is off.

Nothing can be written through a `str`.

## Comparison

The language gives `str` no `==`. The standard library adds `==` and `!=`, which compare the bytes, so a `str` can also be matched against string literals.

```celvi
~ mod example
~
~ use std.io.printLine
~
describe: fun(command: str) -> str => match command
{
	"start" => "starting"
	"stop" => "stopping"
	else => "unknown"
}

main: fun
{
	val command: str = "stop"
	val isStop = command == "stop"
	printLine("{describe(command)} {isStop}")
}
```

```output
stopping true
```

## `cstr`

A `cstr` takes 8 bytes, aligned to 8, and has no length. C functions such as `strlen` look for the zero byte. `c[i]` reads byte `i` as a `u8`, and the index is not checked.

A `cstr` can be `null`, which is its default. `==`, `!=`, `<`, `<=`, `>`, and `>=` compare addresses, as with pointers. A `cstr` has no arithmetic, and nothing can be written through it.

A `str` is made from a `cstr` by giving the length, as in `str(text, strlen(text))`.

```celvi
~ mod example
~
~ use std.io.printLine
~
ext
{
	strlen: fun(text: cstr) -> usize
}

main: fun
{
	val word: cstr = "hello"
	val text = str(word, strlen(word))
	printLine("{text} {text.byteLength} {word[4]} {word[5]} {word == null}")
}
```

```output
hello 5 111 0 false
```

## Conversions and C

A `cstr` converts on its own to `imm`, `imm[u8]`, and `imm[i8]`. A conversion to the writable `ptr`, `ptr[u8]`, or `ptr[i8]` is written out, as in `ptr[u8](c)`. A conversion the other way, to a `cstr`, is written out too, as in `cstr(bytes)`, and so are conversions to and from `usize` and `isize`.

A `str` does not convert to a `cstr`, and cannot appear in an `ext` signature.

## String literals

A string literal has no type of its own. It becomes a `str` or a `cstr` where it is used. As a `cstr`, its bytes are followed by a zero that a `str`'s `byteLength` does not count. [Literals](literals.md) has the full syntax.

A local declared from a string literal takes its type from how it is used, and is a `str` when nothing decides. A local used both ways is an error.

## Constant strings

String literals, `const` declarations of type `str` or `cstr`, and the results of `nameOf` are constant strings. `nameOf` also becomes a `str` or a `cstr` where it is used.

`+` joins only constant strings, at compile time, and so does an interpolated string whose holes are all constant strings. A `str` constant and a `cstr` constant do not join.

```celvi
~ mod example
~
~ use std.io.printLine
~
greeting: const str = "hello"

main: fun
{
	val line = greeting + ", world"
	val title: cstr = "{nameOf(main)}!"
	printLine("{line} {title}")
}
```

```output
hello, world main!
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Index 5 is out of range for 'str' | A constant index on a literal is past its end. |
| index out of bounds | An index is past the end at run time. This panic stops the program. |
| Cannot write through 'str' | Something is written through a `str`. |
| Cannot reassign read-only properties | `data` or `byteLength` is assigned. |
| Cannot return addresses of locals | A `str` built from a local's address is returned. |
| Cannot use 'str' in 'ext' signatures | An `ext` signature has a `str`. |
| Cannot convert type 'str' to 'cstr' | A `str` is used where a `cstr` is expected. |
| No operation defined for '+' between 'cstr' and 'integer literal' | A `cstr` is used in arithmetic. |
| Cannot write through 'cstr' | Something is written through a `cstr`. |
| Cannot convert type 'cstr' to 'ptr[u8]' | A conversion to a writable pointer is not written out. |
| Cannot infer the type of 'greeting' from 'str' and 'cstr' | A local declared from a string literal is used both as a `str` and as a `cstr`. |
| No operation defined for '+' between 'str' and 'cstr' | A `str` constant and a `cstr` constant are joined. |

## See also

- [`str`](../text.md#str) and [`cstr`](../text.md#cstr) in the guide
- [`fstr`](fstr.md), [`array`](array.md), [`ptr` and `imm`](ptr.md)
- [Literals](literals.md), [`sizeOf`, `alignOf` and `nameOf`](sizeof.md), [Conversions](conversions.md)
- [Text](celvi-std:std/text/Text) in the standard library
