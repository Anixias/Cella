# `use`

`use` imports names from another module, so a file can write them without the module's name.

```celvi
~ mod example
~
use std.io.printLine
use std.math.[max, min]

main: fun
{
	printLine("{min(3, 8)} {max(3, 8)}")
}
```

```output
3 8
```

## Syntax

```forms
use module.name
use module.[name, name]
use module.*
use module.nested
```

```forms
use when condition
```

## Placement

`use` lines come after the `mod` line and before every declaration, `ext` blocks included.

An import applies to the file it is written in, not to the module's other files. Imported names can still be written in full.

## Paths

`use module.name` imports one declaration, or a module nested in `module`, which the file then names by its last part. A list in brackets imports several. `use module.*` imports every declaration of the module, but not the modules nested in it.

A path always starts at the top of the module tree. Declarations in scope never hide it, and it is not written with `mod.`. A path that leads nowhere is an error, with a suggestion when a name is close.

An import keeps the declaration's name. There is no way to rename it.

```celvi group=paths file=main.ce
~ mod example
~
~ use std.io.printLine
use game.physics
use geometry.[area, Point]

main: fun
{
	val point = Point(2, 3)
	printLine("{area(point)} {physics.fall(2)}")
}
```

```celvi group=paths file=geometry.ce
mod geometry

Point: rec { x: i32, y: i32 }

area: fun(point: Point) -> i32 => point.x * point.y
```

```celvi group=paths file=game/physics.ce
mod game.physics

fall: fun(time: i32) -> i32 => 5 * time * time
```

```output
6 20
```

A declaration the file cannot see cannot be named in an import. One that comes in through `*` cannot be used either. [Visibility](visibility.md) describes what a file can see.

## Imports and the module's own names

Imported functions and the module's own functions with the same name form one set of overloads. A module function with the same parameters as an imported one hides it. Any other name that comes in through `*` is hidden by a module declaration with the same name.

```celvi group=own file=main.ce
~ mod example
~
~ use std.io.printLine
use shapes.*

perimeter: fun(side: i32) -> i32 => side * 3

main: fun
{
	printLine("{perimeter(5)} {shapes.perimeter(5)} {square(4)}")
}
```

```celvi group=own file=shapes.ce
mod shapes

perimeter: fun(side: i32) -> i32 => side * 4
square: fun(side: i32) -> i32 => side * side
```

```output
15 20 16
```

Naming something in an import that the module also declares is an error at both places, unless both are functions.

## Clashes between imports

Imports never hide each other. Two imports that bring in the same name are an error only where the name is used. Functions with different parameters are overloads as usual.

## Project imports

The project file's `Imports` setting lists imports that apply to every file of the project, written as strings, such as `Imports = ["geometry.area", "shapes.*"]`. A library's `Prelude` lists imports that every project referencing it gets.

## Repeated and unused imports

Naming the same declaration twice in one file's imports is an error at both places, and so is the same `*` import twice.

An import that the file never uses gets a hint from the `UnusedImport` lint. When only some names of a list are unused, each of them gets the hint.

A `use` line gets a hint from the `RedundantImport` lint when `Imports` or a `Prelude` already imports what it names. So does a line that names a declaration that a `*` import of the same file brings in, or that the file's own module declares.

## Conditional files

`use when condition` keeps or leaves out the whole file. It must come directly after the `mod` line. [`when`](when.md) covers conditions.

## Diagnostics

| Message | Cause |
| --- | --- |
| Imports must precede all other declarations | A `use` line comes after a declaration. |
| Module 'gemoetry' not found | A path names a module that does not exist. |
| Module 'geometry' has no member 'missing' | A path names something its module does not declare. |
| 'geometry.area' is not a module | A path goes on past something that is not a module. |
| 'area' is imported more than once | One file's imports name the same declaration twice. |
| 'geometry.*' is imported more than once | One file has the same `*` import twice. |
| 'game.tool' is private to its module | An import names a declaration the file cannot see. |
| 'Point' is ambiguous | An import names something the module also declares, and they are not both functions. |
| Call to 'area' is ambiguous | A call cannot choose between functions that two imports bring in. |
| Reference to 'Point' is ambiguous | A name that two imports bring in is used. |
| Unused import | The file never uses an import. This is a hint. |
| Redundant import | A `use` line names something that is already imported or that the module declares. This is a hint. |
| 'use when' must directly follow the module name | `use when` is not directly after the `mod` line. |

## See also

- [Imports](../modules.md#imports) in the guide
- [Imports and the module's own names](../modules.md#imports-and-the-modules-own-names), [Project imports](../modules.md#project-imports)
- [`Imports` and `Prelude`](project-settings.md#imports-and-prelude), [Lints](project-settings.md#lints) in project settings
- [`mod`](mod.md), [Visibility](visibility.md), [`when`](when.md)
