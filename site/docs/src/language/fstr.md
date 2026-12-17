# `fstr`

`fstr[Trait]` holds a string template, for a function to write out as it chooses. A template has the literal pieces of a string with holes, each hole's format spec, and a pointer to each hole's value.

```celvi
~ mod example
~
~ use std.fmt.Display
~ use std.io.print
~ use std.io.printLine
~
log: fun(text: fstr[Display])
{
	print("[log] ")
	printLine(text)
}

main: fun
{
	val count = 3
	log("{count} files, {count * 2} lines")
}
```

```output
[log] 3 files, 6 lines
```

## Syntax

```forms
fstr[Trait]
"text {value} text {value:spec}"
fstr[Trait]("text {value}")
```

## Making a template

A string literal with holes becomes a template where an `fstr[K]` is expected. Each hole is an expression, and its type must implement `K`. The holes are evaluated left to right when the template is made.

A string without holes, or a `str` value, becomes a template with no holes and one piece. Nothing else converts.

When a function is overloaded for `str` and for a template, a string without holes goes to the `str` overload, and a string with holes to the template.

```celvi
~ mod example
~
~ use std.fmt.Display
~ use std.io.print
~ use std.io.printLine
~
write: fun(text: str) => printLine("plain {text}")

write: fun(text: fstr[Display])
{
	print("template ")
	printLine(text)
}

main: fun
{
	val count = 2
	write("no holes")
	write("{count} holes")
}
```

```output
plain no holes
template 2 holes
```

## Format specs

A hole may end in a format spec, a `:` and any text up to the closing brace, as in `{price:f2}`. The spec is passed along as text, and its meaning is up to the code that reads it.

## The trait

`K` must be exactly one trait. A generic declaration can leave it open with a `K: trait` parameter.

The standard library's `print`, `printLine`, and `format` take an `fstr[Display]`.

## Members

| Member | Type | Gives |
| --- | --- | --- |
| `holes` | `usize` | the number of holes |
| `piece(i)` | `str` | the text before hole `i`, and for `piece(holes)`, the text after the last hole |
| `spec(i)` | `str` | the format spec of hole `i`, empty when it has none |
| `value(i)` | `dyn[K]` | a trait object for hole `i`'s value |

The members cannot be assigned to. An index past the end stops the program.

```celvi
~ mod example
~
~ use std.io.print
~ use std.io.printLine
~
Show: trait
{
	show: fun(self, spec: str)
}

i32: impl Show
{
	show: fun(self, spec: str) => match spec
	{
		"hex" => print("{self:x}")
		else => print("{self}")
	}
}

say: fun(text: fstr[Show])
{
	for i in 0..text.holes
	{
		print(text.piece(i))
		text.value(i).show(text.spec(i))
	}

	printLine(text.piece(text.holes))
}

main: fun
{
	val color = 16753920
	say("{color:hex} is {color}, {color / 2} at half")
	val kept = fstr[Show]("{color} again")
	say(kept)
}
```

```output
ffa500 is 16753920, 8376960 at half
16753920 again
```

## Lifetime

A template holds pointers to its holes' values, not the values, so it is good only as long as they are. A value computed in a hole, such as a call's result, is kept until the end of the block.

A template with holes cannot be returned, or kept in `self` by the constructor that made it.

## Representation

An `fstr[K]` takes 24 bytes, aligned to 8. It copies, and the copy shares the same values. It cannot appear in an `ext` signature.

An `fstr` has no default, so it does not meet `T: default`. A variable of the type must be given a value before it is used.

## Outside templates

Outside a template, a string with holes is a constant string, and every hole must be a constant string, as [`str` and `cstr`](str.md) describes.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'f64' doesn't implement 'Show' | A hole's type does not implement the template's trait. |
| Cannot convert type 'cstr' to 'fstr[Show]' | A value other than a string or a `str` is used as a template. |
| 'i32' is not a trait | `K` is not a trait. |
| 'fstr' takes one generic argument | `fstr` does not have exactly one argument. |
| Cannot use uninitialized values | A variable of an `fstr` type is used before it is given a value. |
| Cannot return templates with holes | A template with holes is returned. |
| Cannot keep templates with holes | A template with holes is kept in `self` by the constructor that made it. |
| Cannot use 'fstr[Show]' in 'ext' signatures | An `ext` signature has an `fstr`. |
| Cannot reassign read-only properties | A member of a template is assigned to. |
| index out of bounds | A member is given an index past the end. This panic stops the program. |

## See also

- [String templates](../templates.md) in the guide
- [Templates](templates.md), [`str` and `cstr`](str.md), [`dyn`](dyn.md)
- [`trait`](trait.md), [Literals](literals.md)
- [Display](celvi-std:std/fmt/Display) in the standard library
