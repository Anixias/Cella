# Lines and separators

A new line ends a statement. The members of a list in braces are separated by a `,` or by a new line.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val width = 3
	val height = 4
	val area = width *
		height
	printLine("{area}")
}
```

```output
12
```

## Syntax

```forms
statement
statement statement

left +
	right

name: rec { member, member }

name: rec
{
	member
	member
}
```

## Statements

A new line ends a statement. There are no semicolons. Two statements can share a line when it is clear where the second one starts, as in `val width = 3 val height = 4`.

A block comment that spans lines counts as a new line. One within a line counts as a space.

## Breaking expressions

Whether an expression goes on to the next line depends on where the line breaks.

| Line break | Effect |
| --- | --- |
| After a binary operator, an assignment operator, `is`, or `=>` | The expression goes on. |
| Before `+`, `-`, or `*` | A new statement starts, since these can also start an expression. |
| Before any other binary operator, an assignment operator, `is`, or `=>` | An error. |
| Inside `( )` or `[ ]` | No effect. Arguments and array elements can be split anywhere. |
| Before a call's `(` or an index's `[` | A new statement starts. |
| Before `.` | The expression goes on, so a chain of member accesses can have one per line. |
| After a prefix operator, such as `-`, `!`, `~`, `@`, or `*` | An error. The operand must be on the same line. |

```celvi
~ mod example
~
~ use std.io.printLine
~
Size: rec { width: i32, height: i32 }

area: fun(size: Size) -> i32 =>
	size.width * size.height

main: fun
{
	val size = Size(
		3,
		4
	)
	val large = area(size) > 10 &&
		size.width > 2
	val width = size
		.width
	printLine("{area(size)} {large} {width}")
}
```

```output
12 true 3
```

## Separating members

In braces, such as fields, enum cases, and `match` arms, neighboring members are separated by a `,` on the same line or by a new line, never both. A `,` cannot end a line or follow the last member.

```celvi
~ mod example
~
~ use std.io.printLine
~
Color: enum
{
	red
	green
}

main: fun
{
	val code = match Color.green { red => 1, green => 2 }
	printLine("{code}")
}
```

```output
2
```

Lists in parentheses and brackets, such as arguments, parameters, and array elements, always use `,`, and cannot end with one either. Top-level declarations are separated by new lines only.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot start a line with '&&' | A line starts with a binary operator, an assignment operator, `is`, or `=>`. |
| Cannot use values as statements | A line starts with `+`, `-`, or `*`, so it is a new statement. |
| Expected an expression | A prefix operator's operand is on the next line. |
| Cannot separate members on separate lines with ',' | A `,` ends a line in braces. |
| Cannot end lists with ',' | A `,` follows the last member of a list. |
| Expected ',' or a new line before the next member | Two members share a line without a `,`. |

## See also

- [Lines and statements](../lexical-structure.md#lines-and-statements) and [Separating members](../lexical-structure.md#separating-members) in the guide
- [Source files](source-files.md)
- [Comments](comments.md)
