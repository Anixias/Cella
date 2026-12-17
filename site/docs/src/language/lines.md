# Lines and separators

A new line ends a statement, and the members of a list in braces are separated by a `,` or by a new line.

## Forms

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

## Rules

- A new line ends a statement. There are no semicolons. Two statements can share a line when it's clear where the second one starts, as in `val width = 3 val height = 4`.
- An expression goes on to the next line when its line ends with a binary operator, an assignment operator, `is` or `=>`.
- A line can't start with a binary operator, an assignment operator, `is` or `=>`: "Cannot start a line with '&&'". `+`, `-` and `*` can also start an expression, so a line that starts with one of them is a new statement: "Cannot use values as statements".
- Inside `( )` and `[ ]`, new lines mean nothing, so arguments and array elements can be split anywhere.
- A call's `(` and an index's `[` must be on the same line as what they apply to. On the next line they start a new statement.
- A line can start with `.`, so a chain of member accesses can have one per line.
- A prefix operator, such as `-`, `!`, `~`, `@` or `*`, needs its operand on the same line: "Expected an expression".
- A block comment that spans lines counts as a new line. One within a line counts as a space.
- In braces, such as fields, enum cases and `match` arms, neighboring members are separated by a `,` on the same line or by a new line, never both:
  - a `,` at the end of a line: "Cannot separate members on separate lines with ','";
  - a `,` after the last member: "Cannot end lists with ','";
  - two members on one line without one: "Expected ',' or a new line before the next member".
- Lists in parentheses and brackets, such as arguments, parameters and array elements, always use `,`, and they can't end with one either.
- Top-level declarations are separated by new lines only.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Size: rec { width: i32, height: i32 }

Color: enum
{
	red
	green
}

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
	val code = match Color.green { red => 1, green => 2 }
	val width = size
		.width
	printf("%d %d %d %d\n", area(size), large, code, width)
}
```

```output
12 1 2 3
```

## See also

- [Lines and statements](../lexical-structure.md#lines-and-statements) and [Separating members](../lexical-structure.md#separating-members) in the guide
- [Source files](source-files.md)
- [Comments](comments.md)
