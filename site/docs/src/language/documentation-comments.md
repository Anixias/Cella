# Documentation comments

A `///` comment describes the declaration below it, in Markdown. Editors and `celvi docs` show that text.

```celvi
~ mod example
~
~ use std.io.printLine
~
/// A whole number of seconds.
Duration: rec
{
	/// How many seconds, never negative.
	seconds: i32
}

/// Adds two durations.
///
/// @first The duration to start from.
/// @second The duration to add.
add: fun(first: Duration, second: Duration) -> Duration =>
	Duration(first.seconds + second.seconds)

main: fun
{
	val total = add(Duration(30), Duration(15))
	printLine("{total.seconds}")
}
```

```output
45
```

## Syntax

```forms
/// Summary.
///
/// More text.
///
/// @parameter Text.
/// @ret Text.
/// @panic Text.
declaration

/// @use [name]
declaration
```

```forms
@[name]
@[Type.member]
@[name(Type, Type)]
@[$keyword]
```

## Placement

A comment belongs to the next declaration, and blank lines between them do not matter. Types, traits, functions, methods, operators, constructors, properties, fields, enum cases, constants, and module variables can have one, private ones included.

A comment anywhere else is reported, such as above a `use` line, an `ext` or `impl` block, or a local variable, or after code on the same line.

## Modules

A module is described above the `mod` line of a file that declares nothing, by convention `doc.ce`. A file with declarations cannot describe its module. When two files describe one module, each is reported, and their texts are joined in file name order.

## Text

The text is Markdown. Its first paragraph is the summary that completion lists and tables show.

A `celvi` code block is an example, written as the inside of a program with `use` lines first. An `output` block after it shows what it prints.

## Labels

Labels start a line after the text, and each runs until the next one.

| Label | Describes |
| --- | --- |
| `@name` | The parameter, type or value parameter, or enum case's value of that name. |
| `@ret` | The result, errors included. |
| `@panic` | When it panics. |

A label used twice is reported on both. A label inside a line is text, and is reported. `@@` writes an `@`, and an `@` after a letter or digit, as in an email address, is text.

```celvi
~ mod example
~
~ Duration: rec { seconds: i32 }
~
/// Makes a duration @[factor] times as long.
///
/// @duration The duration to scale.
/// @factor How many times as long to make it.
/// @ret The longer duration.
/// @panic If @[factor] is negative.
scale: fun(duration: Duration, factor: i32) -> Duration
{
	if factor < 0
		panic "negative factor"
	ret Duration(duration.seconds * factor)
}
~
~ main: fun
~ {
~ 	val _ = scale(Duration(45), 2)
~ }
```

## Sharing comments

`@use [name]` takes what the comment leaves out from another declaration's comment. It drops labels for parameters this one does not have. Overloads share a comment this way. Comments cannot use each other in a circle.

```celvi
~ mod example
~
~ Duration: rec { seconds: i32 }
~
/// Adds two durations.
///
/// @first The duration to start from.
/// @second The duration to add.
add: fun(first: Duration, second: Duration) -> Duration =>
	Duration(first.seconds + second.seconds)

/// @use [add(Duration, Duration)]
/// @seconds How many seconds to add.
add: fun(first: Duration, seconds: i32) -> Duration =>
	Duration(first.seconds + seconds)
~
~ main: fun
~ {
~ 	val _ = add(add(Duration(30), 15), Duration(15))
~ }
```

A member that implements a trait's member shows the trait's comment unless it has its own.

## Links

`@[name]` links to a declaration, which must exist. Brackets without the `@` and text in backticks are never links. A link must be usable where the comment is.

A single name is looked up among the parameters and type parameters first, then the members of the type the comment is in or above, then what the file can name, and then everything the project can see. No `use` line is needed. A longer path picks one of several matches.

Types in parentheses pick one overload, as in `@[add(Duration, i32)]`. Without them, the link means all of them. Operators are written as declared, as in `@[List.[]]`.

`@[$true]` names a keyword, reserved or contextual, such as `@[$null]` or `@[$copy]`, and shows it as code. A plain link cannot, because `new`, `drop`, `in`, `for`, and `panic` also name operators. `@use` takes only names.

```celvi
~ mod example
~
~ Duration: rec { seconds: i32 }
~
~ add: fun(first: Duration, seconds: i32) -> Duration => Duration(first.seconds + seconds)
~
/// Whether one duration is longer than another. To lengthen one, use @[add(Duration, i32)].
///
/// @ret @[$true] if @[first] is longer, @[$false] if it is as long or shorter.
isLonger: fun(first: Duration, second: Duration) -> bool => first.seconds > second.seconds
~
~ main: fun
~ {
~ 	val _ = isLonger(add(Duration(60), 30), Duration(60))
~ }
```

## Checking

Mistakes are reported by the `Documentation` lint, a warning by default. The `MissingDocumentation` lint, off by default, reports `pub` declarations and their public members that have no comment. Comments in code that [`when`](when.md) leaves out are not checked.

## Diagnostics

| Message | Cause |
| --- | --- |
| Documentation comments must be above a declaration | A comment is somewhere other than above a declaration. |
| 'game' must be documented in a file without declarations | A module is described in a file with declarations. |
| 'game' is documented more than once | Two files describe one module. Each is reported. |
| 'add' has no parameter 'c' | A label names a parameter that does not exist. |
| 'close' returns nothing | `@ret` describes a function that returns nothing. |
| '@a' is declared more than once | A label is used twice. Both are reported. |
| '@b' is not at the start of a line | A label is inside a line. |
| 'show' uses its own documentation | Comments use each other in a circle. |
| 'mvoe' not found | A link names nothing. |
| Reference to 'notFound' is ambiguous | A single name matches several declarations. |
| 'grow' is private to its type | A link is not usable where the comment is. |
| 'ture' is not a keyword | `@[$...]` names something that is not a keyword. |

## See also

- [Lints](project-settings.md#lints) in project settings
- [Comments](comments.md)
- [Source files](source-files.md)
