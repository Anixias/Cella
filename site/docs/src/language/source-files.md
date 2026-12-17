# Source files

A program is written in `.ce` files of UTF-8 text, and each file starts with a `mod` line that names its module.

## Forms

```forms
mod name

declarations
```

```forms
mod name.part.part

declarations
```

## Rules

- A project's files are every `.ce` file in its project file's folder and the folders below it. A folder with a `.celp` file of its own is a separate project, and folders that are links to other places are skipped.
- A file's name and folder don't decide its module. Its `mod` line does, and all files with the same `mod` line form one module.
- The `mod` line comes first, with only comments and blank lines before it:
  - a file without one: "All files must begin with a module name";
  - a file with something else first: "Module name must precede all other declarations or imports";
  - a second `mod` line, reported on both: "Cannot declare more than one module name".
- The text is UTF-8, with or without a byte order mark. Anything else is an error: "Invalid UTF-8".
- Lines end in `\n`, `\r\n` or `\r`. Spaces and tabs separate tokens and mean nothing else, so indentation is never significant.
- Characters that editors may show differently from how the compiler reads them are errors anywhere, comments and strings included: the line separators U+0085, U+2028 and U+2029, and the direction controls U+202A to U+202E and U+2066 to U+2069. The message names the character: "Cannot use U+202E in source".
- A character that can't start a token is an error: "Unexpected character '$'".
- Each top-level declaration starts on a new line: "Expected a new line before the next declaration".
- A file that has only a `mod` line with a [documentation comment](documentation-comments.md) above it describes its module. By convention it's called `doc.ce`.

## Example

```celvi group=files file=main.ce
mod game

ext
{
	printf: fun(format: cstr, ...) -> i32
}

main: fun
{
	printf("%d\n", area(3, 4))
}
```

```celvi group=files file=shapes.ce
// Notes about this file can come before the mod line.
mod game

area: fun(width: i32, height: i32) -> i32 => width * height
```

```celvi group=files file=doc.ce
/// Works out the sizes of the board's pieces.
mod game
```

```output
12
```

## See also

- [Source files](../lexical-structure.md#source-files) in the guide
- [Modules and visibility](../modules.md)
- [What a project is](../projects.md#what-a-project-is)
- [Lines and separators](lines.md)
