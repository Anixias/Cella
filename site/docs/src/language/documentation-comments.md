# Documentation comments

A `///` comment describes the declaration below it, in Markdown, and editors and `celvi docs` show that text.

## Forms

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

## Rules

- A comment belongs to the next declaration, and blank lines between them don't matter. Types, traits, functions, methods, operators, constructors, properties, fields, enum cases, constants and module variables can have one, private ones included. Anywhere else, such as above a `use` line, an `ext` or `impl` block or a local variable, or after code on the same line: "Documentation comments must be above a declaration".
- A module is described above the `mod` line of a file that declares nothing, by convention `doc.ce`. In a file with declarations: "'game' must be documented in a file without declarations". Two such files are each reported, "'game' is documented more than once", and their texts are joined in file name order.
- The text is Markdown. Its first paragraph is the summary that completion lists and tables show. A `celvi` code block is an example, written as the inside of a program, `use` lines first, and an `output` block after it shows what it prints.
- Labels start a line after the text, and each runs until the next one. `@` and the name of a parameter, a type or value parameter, or an enum case's value describes it: "'add' has no parameter 'c'". `@ret` describes the result, errors included: "'close' returns nothing". `@panic` says when it panics.
- A label used twice is reported on both: "'@a' is declared more than once". One inside a line is text, and reported: "'@b' is not at the start of a line". `@@` writes an `@`, and an `@` after a letter or digit, as in an email address, is text.
- `@use [name]` takes what the comment leaves out from another declaration's comment, dropping labels for parameters this one doesn't have. Overloads share a comment this way. Comments can't use each other in a circle: "'show' uses its own documentation".
- A member that implements a trait's member shows the trait's comment unless it has its own.
- `@[name]` links to a declaration, which must exist: "'mvoe' not found". Brackets without the `@` and text in backticks are never links.
- A single name is looked up among the parameters and type parameters first, then the members of the type the comment is in or above, then what the file can name, then everything the project can see. No `use` line is needed. A longer path picks one of several matches: "Reference to 'notFound' is ambiguous".
- Types in parentheses pick one overload, `@[add(Duration, i32)]`; without them, the link means all of them. Operators are written as declared: `@[List.[]]`.
- A link must be usable where the comment is: "'grow' is private to its type".
- `@[$true]` names a keyword, reserved or contextual, such as `@[$null]` or `@[$copy]`, and shows it as code. A plain link can't, because `new`, `drop`, `in`, `for` and `panic` also name operators: "'ture' is not a keyword". `@use` takes only names.
- Mistakes are reported by the `Documentation` lint, a warning by default. The `MissingDocumentation` lint, off by default, reports `pub` declarations and their public members that have no comment. Comments in code that [`when`](when.md) leaves out aren't checked.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
/// A whole number of seconds.
Duration: rec
{
	/// How many seconds, never negative.
	seconds: i32
}

/// Adds time to a duration. To make one longer by a factor, use @[scale].
///
/// @first The duration to start from.
/// @second The duration to add.
add: fun(first: Duration, second: Duration) -> Duration =>
	Duration(first.seconds + second.seconds)

/// @use [add(Duration, Duration)]
/// @seconds How many seconds to add.
add: fun(first: Duration, seconds: i32) -> Duration =>
	Duration(first.seconds + seconds)

/// Whether one duration is longer than another.
///
/// @ret @[$true] if @[first] is longer, @[$false] if it's as long or shorter.
isLonger: fun(first: Duration, second: Duration) -> bool => first.seconds > second.seconds

/// Makes a duration @[factor] times as long.
///
/// @panic If @[factor] is negative.
scale: fun(duration: Duration, factor: i32) -> Duration
{
	if factor < 0
		panic "negative factor"
	ret Duration(duration.seconds * factor)
}

main: fun
{
	val total = scale(add(Duration(30), 15), 2)
	printf("%d\n", total.seconds)
	if isLonger(total, Duration(60))
		printf("longer than a minute\n")
}
```

```output
90
longer than a minute
```

## See also

- [Lints](project-settings.md#lints) in project settings
- [Comments](comments.md)
- [Source files](source-files.md)
