# Project settings

A project file, the `.celp` file in a project's folder, holds the settings that say what the project builds and how. It is written in TOML.

```celp
OutputType = "Executable"
CelviVersion = "0.1.0"
Content = ['assets']

[Flags]
verbose = false

[When.release]
DebugInfo = false
```

## Syntax

```text
Setting = value
Setting = ["value", "value"]

[Table]
name = value

[[ProjectReferences]]
Path = 'path'

[When."condition"]
Setting = value
```

## Project files

`OutputType` is the one setting every project file needs. Every other setting can be left out.

Setting names are case-sensitive, and any other name is an error. A setting cannot be given twice. A folder holds at most one project file.

The compiler checks the whole file before building and reports every problem it finds, each naming the setting and the table it is in. Mistakes in the TOML itself are reported with their line.

Some settings can change in some builds, through [`When` tables](#when-tables).

## Settings

| Setting | Values | Default | In `When` tables |
| --- | --- | --- | --- |
| `OutputType` | `"Executable"`, `"WindowedExecutable"`, `"SharedLibrary"`, `"StaticLibrary"` | required | no |
| `CelviVersion` | a version such as `"0.1.0"` | none | no |
| `StandardLibrary` | `"Full"`, `"Core"`, `"None"` | `"Full"` | no |
| `SystemLinkPreference` | `"Dynamic"`, `"Static"` | `"Dynamic"` | yes |
| `AssemblyName` | a file name | the project file's name | yes |
| `BoundsChecks` | `true`, `false` | `true` | yes |
| `OverflowChecks` | `true`, `false` | `true` in debug builds, `false` in release builds | yes |
| `DebugInfo` | `true`, `false` | `true` | yes |
| `Referenceable` | `true`, `false` | `false` | yes |
| `Imports` | a list of import paths | none | no |
| `Prelude` | a list of import paths | none | no |
| `Content` | a list of paths and patterns | none | no |
| `[Flags]` | flag names set to `true` or `false` | none | no |
| `[Lints]` | lint names set to `"Off"`, `"Hint"`, `"Warning"`, or `"Error"` | each lint's own level | yes |
| `[Naming]` | kinds of names set to patterns | the usual style | no |
| `[[ProjectReferences]]` | `Path` and `Alias` | none | yes |
| `[When."..."]` | a condition and the settings it changes | none | |

## OutputType

What the project builds. `name` is the [`AssemblyName`](#assemblyname). An executable needs a [`main` function](../functions.md#the-main-function).

| Value | Builds | Windows file | Linux file |
| --- | --- | --- | --- |
| `"Executable"` | a program | `name.exe` | `name` |
| `"WindowedExecutable"` | a program that opens no console window on Windows | `name.exe` | `name` |
| `"SharedLibrary"` | a library loaded when a program starts | `name.dll` | `libname.so` |
| `"StaticLibrary"` | a library linked into each program that uses it | `name.lib` | `libname.a` |

## CelviVersion

The version of Celvi the project is written for. It is a full version with three numbers, such as `"0.1.0"` or `"0.2.0-dev"`. `celvi new` writes the version that created the project.

The [launcher](../projects.md#the-launcher) runs the compiler of the pinned version, which must be installed, and the newest installed one for a project without a pin. A project pinned to a newer version than the compiler is an error. One pinned to an older version gets a warning and builds.

## StandardLibrary

How much of the standard library the project references.

| Value | References |
| --- | --- |
| `"Full"` | all of the standard library |
| `"Core"` | only the parts that do not depend on the operating system |
| `"None"` | nothing |

With `"None"`, no `panic` is visible unless the project declares or imports one, as [Checks and panics](../panics.md#declaring-a-panic-operator) shows.

## SystemLinkPreference

How a program links the C runtime when it is built for Windows with Visual Studio's C++ build tools. `"Dynamic"` uses the runtime's DLLs, and `"Static"` copies the runtime into the program. Other builds link the C runtime the same way with either value.

All projects in one program must agree, in every build. A program that links the C runtime statically cannot use a shared library project, and a library used by two programs that link it differently is an error. [Linking the C runtime](../calling-c.md#linking-the-c-runtime) covers linking.

## AssemblyName

The name of the output file, without its extension or `lib` prefix. It defaults to the project file's name, so `game.celp` builds `game.exe`. It must be a file name, so it cannot be empty or hold a path. A shared library's name must be ASCII, and two projects in one program cannot build files with the same name.

## BoundsChecks

Whether indexing an array or a string checks that the index is in range, and panics when it is not. On by default in every build. The built-in flag `boundsChecks` says whether the checks are on. [Turning checks on and off](../panics.md#turning-checks-on-and-off) covers the checks.

## OverflowChecks

Whether arithmetic checks for overflow, and panics when a result does not fit its type. On by default in debug builds and off in release builds. The built-in flag `overflowChecks` says whether the checks are on. [Overflow](../numbers.md#overflow) covers what happens without them.

## DebugInfo

Whether the build writes debug information for debuggers. On by default, in release builds too.

## Referenceable

Whether other projects can reference this executable and use its `pub` declarations, as they would a library's. A referenceable executable is built as a shared library that holds its code, and a small program that runs it.

The setting applies only to executables. A referenceable executable cannot link the C runtime statically. Referencing an executable that is not referenceable is an error that names the executable's project file.

## Imports and Prelude

`Imports` lists imports for every source file in the project, written as they would be after `use`. `Prelude` lists imports for every project that references this one directly. Each is a list of strings. [Project imports](../modules.md#project-imports) covers both.

## Content

`Content` lists files and folders that the build copies next to the program, for the data a program reads as it runs, such as images, sounds, and levels. Each entry is a path relative to the project's folder. It can use the wildcards `*` for any part of a name, `?` for any one character, and `**` for any number of folders.

```celp
OutputType = "Executable"
Content = ['assets', 'levels/*.txt', '**/*.png']
```

Each file keeps its path, so `assets/hero.png` is copied to `bin/assets/hero.png`. A folder copies everything in it. A library's `Content` is copied next to every program that uses the library.

A file is copied again only when it changes. Files removed from `Content` stay in `bin` until it is deleted. The project's own `bin` and `obj` folders are never copied from, so `**/*.png` does not pick up earlier copies.

A path without wildcards must exist, and every entry must stay inside the project's folder. A pattern that matches nothing copies nothing. Two different files that would land at the same place in `bin` are an error that names both.

The DLL or shared library of a C library is copied without being listed, as [Linking](../calling-c.md#linking) describes.

## Flags

`[Flags]` declares the project's own flags, each set to `true` or `false`. Code tests them with [`when`](when.md).

```celp group=flags
OutputType = "Executable"

[Flags]
verbose = true
```

```celvi group=flags
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	when verbose
	{
		printLine("starting")
	}

	printLine("done")
}
```

```output
starting
done
```

A flag's name must be an identifier, and it cannot be the name of a built-in flag. `celvi build --flag verbose=false` changes a flag's value for one build, as [Projects and building](../projects.md#flags) shows. [Project flags](../conditional-compilation.md#project-flags) covers flags in code.

The built-in flags are always defined.

| Flag | True when |
| --- | --- |
| `windows`, `linux`, `macos` | building for that operating system |
| `x64`, `x86`, `arm64`, `wasm64` | building for that processor |
| `debug` | building without `--release` |
| `release` | building with `--release` |
| `boundsChecks` | bounds checks are on |
| `overflowChecks` | overflow checks are on |

## Lints

Some of the compiler's hints and warnings come from lints, checks for code that works but is likely a mistake or could be simpler. `[Lints]` sets how each one is reported. `"Off"` drops it, and `"Hint"`, `"Warning"`, and `"Error"` report it at that level. An error from a lint stops the build like any other.

```celp group=lints
OutputType = "Executable"

[Lints]
UnusedLocal = "Error"
NeverChanged = "Off"
```

```celvi error group=lints
~ mod example
~
main: fun -> i32
{
	var count = 3
	val spare = count * 2
	ret count
}
```

```errors
'spare' is never used
```

`count` is a `var` that never changes, which would get a hint, but `NeverChanged` is off.

| Lint | Reports | Level |
| --- | --- | --- |
| `Redundant` | code that changes nothing, such as the `()` in `fun() => 1` | hint |
| `RedundantImport` | imports of names that the project's `Imports` or a referenced project's `Prelude` already bring in | hint |
| `NeverChanged` | `var` variables that are never changed | hint |
| `UnusedLocal` | local variables that are never used | hint |
| `UnusedDeclaration` | functions and globals that nothing uses | hint |
| `UnusedImport` | imports that the file never uses | hint |
| `Naming` | names that do not follow the [`[Naming]`](#naming) rules | hint |
| `UnreachableCode` | code that can never run | warning |
| `FloatPattern` | patterns that compare floats | warning |
| `LargeConstantCopy` | `@` on a constant when that copies more than 256 bytes | warning |
| `SelfConversion` | conversions that call themselves | warning |
| `EndlessRecursion` | functions that call themselves on every path | warning |
| `Documentation` | mistakes in [documentation comments](documentation-comments.md) | warning |
| `MissingDocumentation` | `pub` declarations and their public members without a documentation comment | off |

`UnusedDeclaration` leaves out `pub` declarations, `main`, operators, properties, `ext` functions, declarations with [attributes](attributes.md), and the members that implement a trait. Hints are shown only in builds given `--hints`, as [Hints](../projects.md#hints) describes.

`[When."condition".Lints]` tables change single lints in some builds. `[When.release.Lints]` with `UnusedLocal = "Warning"` keeps release builds going.

## Naming

The `Naming` lint checks every name a project declares against a pattern for its kind. `[Naming]` replaces the pattern for some kinds.

```celp group=naming
OutputType = "Executable"

[Naming]
Constants = "{SCREAMING_CASE}"
Types = "{PascalCase}|C_{PascalCase}"
```

```celvi group=naming
~ mod example
~
~ use std.io.printLine
~
MAX_PLAYERS: const i32 = 4

C_Point: rec
{
	x: i32
}

main: fun
{
	val point = C_Point(MAX_PLAYERS)
	printLine("{point.x}")
}
```

```output
4
```

A pattern is a style in braces, `{PascalCase}`, `{camelCase}`, `{snake_case}`, `{SCREAMING_CASE}`, or `{lowercase}`, with any letters, digits, or `_` before and after it, as in `C_{PascalCase}`. `|` separates patterns a name may match instead.

PascalCase and camelCase names do not allow two capital letters in a row, except after a one-letter word. `HttpServer` and `CPoint` match `{PascalCase}`, and `HTTPServer` does not.

| Kind | Names | Usual pattern |
| --- | --- | --- |
| `Types` | records, enums, and unions | `{PascalCase}` |
| `Traits` | traits | `{PascalCase}` |
| `TypeParameters` | type parameters | `{PascalCase}` |
| `Functions` | functions and methods | `{camelCase}` |
| `Fields` | fields, including payload fields | `{camelCase}` |
| `Properties` | properties | `{camelCase}` |
| `Locals` | local variables, including loop variables and names bound in patterns | `{camelCase}` |
| `Parameters` | parameters, including value parameters and lambda parameters | `{camelCase}` |
| `Constants` | constants, at module level or local | `{camelCase}` |
| `Globals` | module-level `val` and `var` variables | `{camelCase}` |
| `EnumCases` | enum cases | `{camelCase}` |
| `Modules` | each part of a module path | `{camelCase}` |

Names of `ext` declarations and the members of trait implementations are not checked, since their names come from C or from the trait.

## ProjectReferences

Each `[[ProjectReferences]]` table makes the project use another one, usually a library. [Using a library project](../projects.md#using-a-library-project) covers library projects.

| Setting | Meaning |
| --- | --- |
| `Path` | The other project's `.celp` file, relative to this project's folder. Required. |
| `Alias` | A name to reach the other project's modules through. Optional. |

Without an alias, the other project's modules are reached by their own names. With one, they are reached only through the alias, which keeps modules of the same name in different projects apart.

```celp group=alias
OutputType = "Executable"

[[ProjectReferences]]
Path = 'geometry/geometry.celp'
Alias = 'geo'
```

```celp group=alias file=geometry/geometry.celp
OutputType = "StaticLibrary"
```

```celvi group=alias file=geometry/shapes.ce
mod shapes

area: pub fun(width: f64, height: f64) -> f64 => width * height
```

```celvi group=alias
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	printLine("{geo.shapes.area(2.0, 3.0):f1}")
}
```

```output
6.0
```

An alias is an identifier other than a built-in type's name. It cannot name two references or a module of the project. A path must lead to a project file.

## When tables

A `[When."condition"]` table changes settings in the builds where its condition holds. The condition uses flags, built-in or the project's own, with `!`, `&&`, `||`, and parentheses, as in a [`when`](when.md) block. A flag it names must exist. A condition that is a single flag can leave out the quotes, as in `[When.debug]`.

```celp group=when
OutputType = "Executable"

[Flags]
fast = false

[When.debug]
OverflowChecks = false

[When."release || fast"]
BoundsChecks = false
```

```celvi group=when
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	when overflowChecks
	{
		printLine("overflow checks on")
	}
	else
	{
		printLine("overflow checks off")
	}

	when boundsChecks
	{
		printLine("bounds checks on")
	}
}
```

```output
overflow checks off
bounds checks on
```

This is a debug build, so the first table applies and the second does not. A release build, or one with `--flag fast`, also turns bounds checks off.

A setting in a `When` table replaces the one at the top level. Only `SystemLinkPreference`, `AssemblyName`, `BoundsChecks`, `OverflowChecks`, `DebugInfo`, `Referenceable`, `[Lints]`, and project references can go in one. A `Lints` table replaces only the lints it names.

`[[When."condition".ProjectReferences]]` tables add references in the builds where the condition holds, after the ones at the top level.

```celp
[[When.windows.ProjectReferences]]
Path = 'win32/win32.celp'
```

Two tables whose conditions both hold cannot set the same setting or lint.

## Diagnostics

| Message | Cause |
| --- | --- |
| Missing 'OutputType' | The project file has no `OutputType`. |
| Unknown setting 'Optimize' | A setting has a name that is not a setting. |
| 'BoundsChecks' is set more than once | A setting is given twice. Each place is reported. |
| Cannot share a directory with 'other.celp' | A folder holds two project files. |
| 'Program' is not a valid 'OutputType' | `OutputType` has a value that is not listed. |
| '0.1' is not a valid 'CelviVersion' | `CelviVersion` is not a full version with three numbers. |
| Pinned to Celvi 99.0.0, newer than this compiler | The project is pinned to a newer version than the compiler. |
| 'AssemblyName' must be a file name | `AssemblyName` is empty or holds a path. |
| 'BoundsChecks' must be true or false | A setting that takes `true` or `false` has another value. |
| 'Referenceable' only applies to executables | A library sets `Referenceable`. |
| A referenceable executable can't link the C runtime statically | A referenceable executable links the C runtime statically. |
| is an executable without 'Referenceable = true' | A project references an executable that is not referenceable. The message starts with the executable's project file. |
| 'Imports' must be a list of strings | `Imports` or `Prelude` is not a list of strings. |
| Cannot find 'missing.txt' in 'Content' | A `Content` path without wildcards does not exist. |
| '../shared.txt' in 'Content' must stay inside the project's folder | A `Content` entry leaves the project's folder. |
| 'my-flag' is not a valid flag name | A flag's name is not an identifier. |
| Flag 'debug' is built in | A project flag has the name of a built-in flag. |
| 'logging' in [Flags] must be true or false | A flag is set to something other than `true` or `false`. |
| Unknown lint 'Unused' in [Lints] | A lint name does not exist. |
| 'Loud' is not a valid 'Naming' in [Lints] | A lint is set to a level that does not exist. |
| 'max_players' doesn't match {camelCase} | A name does not match the pattern for its kind. This is a hint. |
| 'Pascal' is not a valid 'Types' in [Naming] | A naming pattern is not valid. |
| 'i32' is not a valid alias | An alias is not an identifier, or is a built-in type's name. |
| 'geo' names more than one project reference | Two references have the same alias. |
| 'geo' names a project reference and a module | An alias is also the name of one of the project's modules. |
| Missing 'Path' in [[ProjectReferences]] | A reference has no `Path`. |
| Project 'lib/lib.celp' not found | A reference's `Path` does not lead to a project file. |
| Cannot set 'OutputType' in [When."debug"] | A `When` table sets a setting that it does not accept. |
| Unknown setting 'StandardLibrary' in [When."debug"] | A `When` table sets a setting that it does not accept. |
| 'BoundsChecks' is set more than once, by [When."windows \|\| linux"] and [When."x64"] | Two `When` tables whose conditions both hold set the same setting or lint. |
| Flag 'unknown' not found in [When."debug && unknown"] | A `When` condition names a flag that does not exist. |
| Expected '=' | The TOML itself has a mistake. The message gives its line. |

## See also

- [Projects and building](../projects.md) in the guide
- [Conditional project settings](../conditional-compilation.md#conditional-project-settings)
- [`when`](when.md), [Documentation comments](documentation-comments.md), [Names](names.md)
