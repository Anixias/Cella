# Celvi documentation

The website lives in `site/`: the landing page, and the documentation's chapters as Markdown files in `site/docs/src`, listed in order in `docs/src/SUMMARY.md`. `tools/docs.py` turns them into HTML pages, compiling and running every example on the way. GitHub builds and publishes the website, so the generated pages are never committed.

## Building

The script uses the newest Celvi installed in `CELVI_HOME` (`C:\celvi` or `~/.celvi`), its standard library and its language server. `--version <name>` picks another installed version, and `--celvi <folder>` (or `CELVI_REPO`) uses the Debug build of a Celvi checkout instead. The version's name appears in each page's header. The script runs on Windows and needs Python 3.

```
py site/tools/docs.py
py site/tools/docs.py --only records.md --only enums.md
```

It writes the whole website into `site/out`, or the folder given with `--output`. `--label` sets the version shown in each page's header. Pages use addresses from the site's root, such as `/img/celvi.png`, so look at them through a local web server:

```
py -m http.server -d site/out
```

A full build writes every page and the search index and checks every link. `--only` checks and writes just the named chapters. The script prints each problem it finds and exits with 1 if there were any. Results are cached in `tools/.cache` by example and toolchain, so an unchanged example isn't compiled again until the compiler or standard library changes.

## Writing chapters

A chapter starts with one `#` heading, its title. `##` and `###` headings make the "On this page" list and the anchors other pages link to (`[records](records.md#constructors)`). Paragraphs, lists (`-` or `1.`), tables, `> notes`, `**bold**`, `*italic*`, `` `code` `` and links work as in Markdown.

### Examples

A `celvi` code block is a program. The script builds it as its own project with the standard library referenced, runs it, and checks what it prints:

````
```celvi
mod example

main: fun
{
}
```
````

- An `output` block right after it is the program's expected output (standard output, then standard error). A program that prints needs one, and a mismatch is an error.
- `celvi error` marks a program the compiler must reject. An `errors` block after it lists the expected error messages, one per line, in order; each line must appear in the matching message. The page shows each error under the line it points to.
- `celvi norun` builds the program without running it.
- Lines that start with `~ ` (or are just `~`) are compiled but not shown. Use them for the `mod` line, the `ext` block and other setup that isn't the point of the example. The copy button copies the whole program, hidden lines included.
- `group=name` puts several blocks in one project, each `file=name.ce` (the default is `main.ce`). A `celp group=name` block replaces the project file, and a `celp group=name file=lib/lib.celp` block adds another project file to the group. `output` and `errors` blocks apply to the last example before them, or to `group=name`.
- An `args` block after an example lists the command-line arguments the program gets, and an `options` block lists extra arguments for `celvi build`, such as `--release` or `--flag logging`. Neither is shown on the page.

Other code blocks (`sh`, `powershell`, `text`, a `celp` block without `group`, a `cels` solution file) are never checked. `celp` and `cels` blocks color the settings the compiler knows.

A link to a standard library page is written `[List](celvi-std:std/containers/List#add)` and becomes a link to that page of the reference.

### The usual setup lines

```
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
```

## The language reference

Its pages are in `docs/src/language`, listed in `docs/src/language/SUMMARY.md`, and become `docs/language/`. Each page has the same order: a summary sentence, a small example of the most common use, `## Syntax`, a few short `##` sections that each cover one topic with small examples where they help, `## Diagnostics`, a table of the compiler messages the page's rules lead to, and `## See also`. Pages are written like the standard library's documentation comments: terse, factual, present tense, and in the third person. A `forms` block shows a form: keywords and built-in names are colored as in code, and every other name is shown as a placeholder. A page that lists many things, such as `keywords.md` or `operators.md`, keeps its tables, and `project-settings.md` has a section for each setting. Its examples are checked like a chapter's. The guide links to these pages for keywords, operators, types and project settings instead of having chapters of its own.

The guide, the language reference and the standard library each have their own menu, with buttons at the top of the menu to switch between them.

## The standard library reference

Every build runs `celvi docs` on the standard library of the Celvi it uses, for Windows and Linux, into `tools/.cache/reference`, and turns those pages into `docs/std/`. Each module gets its own group in the menu. `--only std/containers/List.md` builds one of them. A problem in a documentation comment fails the build like a wrong example.

An example in a documentation comment is the inside of a program: `use` lines first, then the statements. The script puts the statements in `main` and imports the module the comment belongs to, so `List[str]()` needs no `use` in `std.containers`. An `output` block after it is checked as in a chapter. Signatures are never compiled, and the type names in them link to their pages.
