# `mod`

A module is a named group of declarations that can span many files. Code in other modules reaches its declarations through its name.

```celvi group=lead file=main.ce
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	printLine("{geometry.area(3, 4)}")
}
```

```celvi group=lead file=geometry.ce
mod geometry

area: fun(width: i32, height: i32) -> i32 => width * height
```

```output
12
```

## Syntax

```forms
module.name
module.part.name
mod.module.name
```

## Modules and files

A file's [`mod` line](source-files.md) names its module. All files with the same `mod` line form one module, and they see each other's declarations as if they were one file. Order does not matter, within a file or across files.

## Naming declarations

A declaration in another module is named with the module first, as in `geometry.area`, `geometry.Point`, and `geometry.Shape.square`. That works for functions, types, traits, constants, module variables, and enum cases. Without the module's name or an [import](use.md), the name is not found.

A module can name its own declarations the same way, as in `example.main`.

A module is not a value, so its name can only come before a `.`.

## Nested modules

A module name with several parts, such as `game.physics`, makes a tree of names. `game` and `game.physics` are separate modules with their own declarations. `game.physics` exists whether or not a module `game` does.

Inside a module, the modules nested directly in it are named by their last part, so `game` can write `physics.fall`. Nothing else is shortened. `game.physics` reaches `game`'s declarations as `game.speed`, and its sibling `game.ai` by that full name.

```celvi group=nested file=main.ce
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val weight = game.physics.Weight.heavy
	printLine("{game.physics.fall(2)} {game.speed()} {i32(weight)}")
}
```

```celvi group=nested file=game/game.ce
mod game

speed: fun -> i32 => physics.gravity * 2
```

```celvi group=nested file=game/physics.ce
mod game.physics

gravity: const i32 = 10

Weight: enum
{
	light
	heavy
}

fall: fun(time: i32) -> i32 => gravity * time * time / 2
```

```output
20 20 1
```

A module cannot have a member with the same name as a module nested in it.

## Hidden module names

A local variable, parameter, or declaration with the same name as a module hides the module. A name that starts with `mod.` always starts from the top of the module tree, as in `mod.geometry.area`.

```celvi group=hidden file=main.ce
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val geometry = 2
	printLine("{mod.geometry.area(geometry, 4)}")
}
```

```celvi group=hidden file=geometry.ce
mod geometry

area: fun(width: i32, height: i32) -> i32 => width * height
```

```output
8
```

## Other projects

Another project's modules are reached by name in the same way. The standard library's are under `std`, as in `std.io.printLine`. Only their `pub` declarations can be used. [Visibility](visibility.md) covers that and the `mod` visibility level.

A module that a program and a library it uses both declare is one module. The program's files in it see the library's `pub` declarations by their plain names, as with `use geometry.*`. A name the program declares there hides the library's declarations of that name.

## Diagnostics

| Message | Cause |
| --- | --- |
| Symbol 'area' not found in this scope | A declaration in another module is named without its module or an import. |
| Cannot use modules as values | A module's name is used other than before a `.`. |
| 'game.physics' is both a module and a member of 'game' | A module has a member with the same name as a module nested in it. Both are reported. |

## See also

- [Modules and visibility](../modules.md) in the guide
- [Source files](source-files.md)
- [`use`](use.md), [Visibility](visibility.md)
- [What a project is](../projects.md#what-a-project-is)
