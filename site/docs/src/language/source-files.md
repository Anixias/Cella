# Source files

A program is written in `.ce` files of UTF-8 text. Each file starts with a `mod` line that names its module.

```celvi group=files file=main.ce
mod game

use std.io.printLine

main: fun
{
	printLine("{area(3, 4)}")
}
```

```celvi group=files file=shapes.ce
// Notes about this file can come before the mod line.
mod game

area: fun(width: i32, height: i32) -> i32 => width * height
```

```output
12
```

## Syntax

```forms
mod name

declarations
```

```forms
mod name.part.part

declarations
```

## Projects and modules

A project's files are every `.ce` file in its project file's folder and the folders below it. A folder with a `.celp` file of its own is a separate project. Folders that are links to other places are skipped.

A file's name and folder do not decide its module. Its `mod` line does, and all files with the same `mod` line form one module.

## The `mod` line

The `mod` line comes first. Only comments and blank lines can come before it. A file has exactly one `mod` line.

## Text

The text is UTF-8, with or without a byte order mark. Lines end in `\n`, `\r\n`, or `\r`. Spaces and tabs separate tokens and mean nothing else, so indentation is never significant.

Characters that editors may show differently from how the compiler reads them are errors anywhere, comments and strings included. They are the line separators U+0085, U+2028, and U+2029, and the direction controls U+202A to U+202E and U+2066 to U+2069.

A character that cannot start a token is an error. Each top-level declaration starts on a new line.

## Module documentation

A file that has only a `mod` line with a [documentation comment](documentation-comments.md) above it describes its module. By convention it is called `doc.ce`.

```celvi group=files file=doc.ce
/// Works out the sizes of the board's pieces.
mod game
```

## Diagnostics

| Message | Cause |
| --- | --- |
| All files must begin with a module name | A file has no `mod` line. |
| Module name must precede all other declarations or imports | Something other than comments and blank lines comes before the `mod` line. |
| Cannot declare more than one module name | A file has a second `mod` line. Both are reported. |
| Invalid UTF-8 | The text is not UTF-8. |
| Cannot use U+202E in source | A line separator or direction control appears in the file. The message names the character. |
| Unexpected character '$' | A character that cannot start a token appears. |
| Expected a new line before the next declaration | A top-level declaration does not start on a new line. |

## See also

- [Source files](../lexical-structure.md#source-files) in the guide
- [Modules and visibility](../modules.md)
- [What a project is](../projects.md#what-a-project-is)
- [Lines and separators](lines.md)
