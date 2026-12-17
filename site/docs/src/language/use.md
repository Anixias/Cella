# `use`

`use` imports names from another module, so a file can write them without the module's name.

## Forms

```forms
use module.name
use module.[name, name]
use module.*
use module.nested
```

```forms
use when condition
```

## Rules

- `use` lines come after the `mod` line and before every declaration, `ext` blocks included: "Imports must precede all other declarations".
- `use module.name` imports one declaration, or a module nested in `module`, which the file can then name by its last part. A list in brackets imports several. `use module.*` imports every declaration of the module, but not the modules nested in it.
- A path always starts at the top of the module tree, so declarations in scope never hide it, and it isn't written with `mod.`.
- An import keeps the declaration's name; there is no way to rename it.
- An import applies to the file it's written in, not to the module's other files. Imported names can still be written in full.
- A path that leads nowhere is an error, with a suggestion when a name is close: "Module 'gemoetry' not found", "Module 'geometry' has no member 'missing'", "'geometry.area' is not a module".
- Naming the same declaration twice in one file's imports is reported at both: "'area' is imported more than once". So is the same `*` import twice: "'geometry.*' is imported more than once".
- A declaration the file can't see can't be named in an import: "'game.tool' is private to its module". One that comes in through `*` can't be used either.
- Imported functions and the module's own functions with the same name form one set of overloads. A module function with the same parameters as an imported one hides it.
- Any other name that comes in through `*` is hidden by a module declaration with the same name.
- Naming something in an import that the module also declares is an error at both places, unless both are functions: "'Point' is ambiguous".
- Imports never hide each other. Two imports that bring in the same name are an error only where the name is used: "Call to 'area' is ambiguous", "Reference to 'Point' is ambiguous". Functions with different parameters are overloads as usual.
- An import that the file never uses gets the hint "Unused import", from the `UnusedImport` lint. When only some names of a list are unused, each of them gets the hint.
- The project file's `Imports` setting lists imports that apply to every file of the project, written as strings: `Imports = ["geometry.area", "shapes.*"]`. A library's `Prelude` lists imports that every project referencing it gets. A `use` line that names something either one already imports gets the hint "Redundant import", from the `RedundantImport` lint, and so does one naming a declaration that a `*` import of the same file brings in or that the file's own module declares.
- `use when condition` keeps or leaves out the whole file. It must come directly after the `mod` line: "'use when' must directly follow the module name". [`when`](when.md) covers conditions.

## Example

```celvi group=imports file=main.ce
~ mod example
~
use game.physics
use geometry.[area, Point]
use shapes.*

~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
perimeter: fun(side: i32) -> i32 => side * 3

main: fun
{
	val p = Point(2, 3)
	printf("%d %d %d\n", area(p), physics.fall(2), square(4))
	printf("%d %d\n", perimeter(5), shapes.perimeter(5))
}
```

```celvi group=imports file=geometry.ce
mod geometry

Point: rec
{
	x: i32
	y: i32
}

area: fun(p: Point) -> i32 => p.x * p.y
```

```celvi group=imports file=shapes.ce
mod shapes

perimeter: fun(side: i32) -> i32 => side * 4
square: fun(side: i32) -> i32 => side * side
```

```celvi group=imports file=game/physics.ce
mod game.physics

fall: fun(time: i32) -> i32 => 5 * time * time
```

```output
6 20 16
15 20
```

```celvi error group=clash file=main.ce
mod example

use geometry.Point

Point: rec
{
	z: i32
}

main: fun
{
}
```

```celvi group=clash file=geometry.ce
mod geometry

Point: rec
{
	x: i32
}
```

```errors
'Point' is ambiguous
'Point' is ambiguous
```

## See also

- [Imports](../modules.md#imports) in the guide
- [Imports and the module's own names](../modules.md#imports-and-the-modules-own-names), [Project imports](../modules.md#project-imports)
- [`Imports` and `Prelude`](project-settings.md#imports-and-prelude), [Lints](project-settings.md#lints) in project settings
- [`mod`](mod.md), [Visibility](visibility.md), [`when`](when.md)
