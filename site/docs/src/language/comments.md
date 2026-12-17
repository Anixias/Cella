# Comments

`//` starts a comment that runs to the end of the line. `/*` starts one that runs to its matching `*/`.

```celvi
~ mod example
~
~ use std.io.printLine
~
// The program starts here.
main: fun
{
	val width = 4 // in tiles
	/* val height = 2 */
	printLine("{width}")
}
```

```output
4
```

## Syntax

```forms
// text

/* text */

/* text
   /* nested */
   text */
```

## Line comments

A line comment runs to the end of its line. Exactly three slashes, `///`, start a [documentation comment](documentation-comments.md) instead. Four or more start an ordinary one.

## Block comments

A block comment runs to its matching `*/`, across lines if needed. Block comments nest, so one can hide code that has block comments of its own. `/**` starts an ordinary block comment. A block comment that is never closed is an error, reported at its `/*`.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val width = 4
	/* val height = 2
	/* the old size */
	*/
	printLine("{width}")
}
```

```output
4
```

## Placement

A comment can go wherever a space can. Within a string or a character literal, `//` and `/*` are text.

A block comment that spans lines counts as a new line, so it can end a statement. Within a line it counts as a space.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val path = "a//b /* text */"
	printLine(path /* not the name */)
}
```

```output
a//b /* text */
```

The compiler does not read comments, apart from documentation comments and the hidden characters that are errors in any [source file](source-files.md).

## Diagnostics

| Message | Cause |
| --- | --- |
| Unterminated block comment | A block comment is never closed. It is reported at its `/*`. |

## See also

- [Comments](../lexical-structure.md#comments) in the guide
- [Documentation comments](documentation-comments.md)
- [Lines and separators](lines.md)
