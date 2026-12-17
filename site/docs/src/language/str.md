# `str` and `cstr`

A `str` is a read-only view of UTF-8 text, a pointer and a length, and a `cstr` is a pointer to zero-terminated text, the strings C uses.

## Forms

```forms
str
cstr
"text"
str(data, byteLength)
```

## Rules

- A `str` takes 16 bytes, aligned to 8: its read-only properties `data`, an `imm[u8]` to the first byte, and `byteLength`, a `usize`. It doesn't own its bytes, and nothing guarantees a zero byte after them. The length counts bytes, not characters.
- `text[i]` reads byte `i` as a `u8`. The index is a `usize`, or an unsigned type that converts to one, and it's checked against `byteLength`: a constant index on a literal is an error, "Index 5 is out of range for 'str'", and any other index past the end stops the program with "index out of bounds", unless the `BoundsChecks` setting is off. Nothing can be written through a `str`: "Cannot write through 'str'", "Cannot reassign read-only properties".
- `str(data, byteLength)` makes a `str` from an `imm[u8]` and a length, without checking that the bytes are UTF-8. Returning one built from a local's address is an error: "Cannot return addresses of locals".
- The default `str` is the empty string, all zero bytes: a null `data` and a `byteLength` of 0. `str()` gives it, and a `var` declared without a value starts with it.
- A `str` can be copied. A copy shares the bytes; only the pointer and the length are copied.
- The language gives `str` no `==`, and `+` joins only constant strings. The standard library adds `==` and `!=`, which compare the bytes, so a `str` can also be matched against string literals.
- A `str` can't appear in an `ext` signature, "Cannot use 'str' in 'ext' signatures", and doesn't convert to a `cstr`: "Cannot convert type 'str' to 'cstr'".
- A `cstr` takes 8 bytes, aligned to 8, and has no length: C functions such as `strlen` look for the zero byte. `c[i]` reads byte `i` as a `u8`, and the index isn't checked.
- A `cstr` can be `null`, which is its default. `==`, `!=`, `<`, `<=`, `>` and `>=` compare addresses, as with pointers. It has no arithmetic: "No operation defined for '+' between 'cstr' and 'integer literal'".
- A `cstr` can't be written through: "Cannot write through 'cstr'". It converts on its own to `imm`, `imm[u8]` and `imm[i8]`. To the writable `ptr`, `ptr[u8]` and `ptr[i8]` it's written out, as in `ptr[u8](c)`: "Cannot convert type 'cstr' to 'ptr[u8]'". The other way is written out too, as in `cstr(bytes)`, and so are conversions to and from `usize` and `isize`.
- A string literal has no type of its own. It becomes a `str` or a `cstr` where it's used, and as a `cstr` its bytes are followed by a zero that a `str`'s `byteLength` doesn't count. A local declared from one takes its type from how it's used, and is a `str` when nothing decides; used both ways, it's an error: "Cannot infer the type of 'greeting' from 'str' and 'cstr'". [Literals](literals.md) has the full syntax.
- String literals, `const` declarations of type `str` or `cstr`, and the results of `nameOf` are constant strings, and `nameOf` too becomes a `str` or a `cstr` where it's used. `+` joins them at compile time, and so does an interpolated string whose holes are all constant strings. A `str` constant and a `cstr` constant don't join: "No operation defined for '+' between 'str' and 'cstr'".
- To make a `str` from a `cstr`, give the length: `str(text, strlen(text))`.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
ext
{
	strlen: fun(text: cstr) -> usize
}

show: fun(text: str) => printf("[%.*s] %zu\n", i32(text.byteLength), text.data, text.byteLength)

main: fun
{
	val word: cstr = "hello world"
	val text = str(word, strlen(word))
	show(text)
	show(str(text.data + 6, 5))
	printf("%c %c %d\n", text[1], word[4], word[11])
	printf("%d %d\n", text == "hello world", word == null)
	val title: cstr = "{nameOf(show)}!"
	printf("%s %zu %zu\n", title, sizeOf(text), sizeOf(word))
}
```

```output
[hello world] 11
[world] 5
e o 0
1 0
show! 16 8
```

## See also

- [`str`](../text.md#str) and [`cstr`](../text.md#cstr) in the guide
- [`fstr`](fstr.md), [`array`](array.md), [`ptr` and `imm`](ptr.md)
- [Literals](literals.md), [`sizeOf`, `alignOf` and `nameOf`](sizeof.md), [Conversions](conversions.md)
- [Text](celvi-std:std/text/Text) in the standard library
