# Comments

`//` starts a comment that runs to the end of the line, and `/*` starts one that runs to its matching `*/`.

## Forms

```forms
// text

/* text */

/* text
   /* nested */
   text */
```

## Rules

- A line comment runs to the end of its line. Exactly three slashes, `///`, start a [documentation comment](documentation-comments.md) instead. Four or more start an ordinary one.
- A block comment runs to its matching `*/`, across lines if needed. Block comments nest, so one can hide code that has block comments of its own.
- `/**` starts an ordinary block comment.
- A block comment that is never closed is an error, reported at its `/*`: "Unterminated block comment".
- A comment can go wherever a space can. Within a string or a character literal, `//` and `/*` are text.
- A block comment that spans lines counts as a new line, so it can end a statement. Within a line it counts as a space.
- The compiler doesn't read comments, apart from documentation comments and the hidden characters that are errors in any [source file](source-files.md).

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
// The program starts here.
main: fun
{
	val width = 4 // in tiles
	/* val height = 2
	/* the old size */
	*/
	val path = "a//b /* text */"
	printf("%d %s\n", width /* not height */, path)
}
```

```output
4 a//b /* text */
```

## See also

- [Comments](../lexical-structure.md#comments) in the guide
- [Documentation comments](documentation-comments.md)
- [Lines and separators](lines.md)
