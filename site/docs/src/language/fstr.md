# `fstr`

`fstr[Trait]` holds a string template: the literal pieces of a string with holes, each hole's format spec, and a pointer to each hole's value, for a function to write out as it chooses.

## Forms

```forms
fstr[Trait]
"text {value} text {value:spec}"
fstr[Trait]("text {value}")
```

## Rules

- A string literal with holes becomes a template where an `fstr[K]` is expected. Each hole is an expression, and its type must implement `K`: "'f64' doesn't implement 'Show'". The holes are evaluated left to right when the template is made.
- A string without holes, or a `str` value, becomes a template with no holes and one piece. Nothing else converts: "Cannot convert type 'cstr' to 'fstr[Show]'".
- When a function is overloaded for `str` and for a template, a string without holes goes to the `str` overload, and a string with holes to the template.
- A hole may end in a format spec: a `:` and any text up to the closing brace, as in `{price:f2}`. The spec is passed along as text, and its meaning is up to the code that reads it.
- `K` must be exactly one trait: "'i32' is not a trait", "'fstr' takes one generic argument". A generic declaration can leave it open with a `K: trait` parameter.
- An `fstr[K]` takes 24 bytes, aligned to 8. It has no default, so it doesn't meet `T: default`, and a variable of the type must be given a value before it's used: "Cannot use uninitialized values". It can be copied, and the copy shares the same values.
- A template holds pointers to its holes' values, not the values, so it's good only as long as they are. A value computed in a hole, such as a call's result, is kept until the end of the block. A template with holes can't be returned, "Cannot return templates with holes", or kept in `self` by the constructor that made it: "Cannot keep templates with holes". It can't appear in an `ext` signature: "Cannot use 'fstr[Show]' in 'ext' signatures".
- The members can't be assigned to: "Cannot reassign read-only properties". An index past the end stops the program with "index out of bounds".
- Outside a template, a string with holes is a constant string, and every hole must be a constant string ([`str` and `cstr`](str.md)).
- The standard library's `print`, `printLine` and `format` take an `fstr[Display]`.

## Members

| Member | Type | Gives |
| --- | --- | --- |
| `holes` | `usize` | the number of holes |
| `piece(i)` | `str` | the text before hole `i`; `piece(holes)` is the text after the last hole |
| `spec(i)` | `str` | the format spec of hole `i`, empty when it has none |
| `value(i)` | `dyn[K]` | a trait object for hole `i`'s value |

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Show: trait
{
	show: fun(self, spec: str)
}

i32: impl Show
{
	show: fun(self, spec: str)
	{
		if spec.byteLength == 1 && spec[0] == 'x'u8
			printf("%x", self)
		else
			printf("%d", self)
	}
}

str: impl Show
{
	show: fun(self, spec: str) => printf("%.*s", i32(self.byteLength), self.data)
}

say: fun(text: fstr[Show])
{
	for i in 0..text.holes
	{
		text.piece(i).show("")
		text.value(i).show(text.spec(i))
	}

	text.piece(text.holes).show("")
}

main: fun
{
	val name: str = "Ada"
	val color = 16753920
	say("{name} picked {color:x}, {color / 2} at half\n")
	val line: str = "a str\n"
	say(line)
	val kept = fstr[Show]("{name} again\n")
	say(kept)
	printf("%zu\n", sizeOf(kept))
}
```

```output
Ada picked ffa500, 8376960 at half
a str
Ada again
24
```

## See also

- [String templates](../templates.md) in the guide
- [Templates](templates.md), [`str` and `cstr`](str.md), [`dyn`](dyn.md)
- [`trait`](trait.md), [Literals](literals.md)
- [Display](celvi-std:std/fmt/Display) in the standard library
