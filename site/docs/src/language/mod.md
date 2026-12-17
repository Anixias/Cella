# `mod`

A module is a named group of declarations that can span many files, and code in other modules reaches its declarations through its name.

## Forms

```forms
module.name
module.part.name
mod.module.name
```

## Rules

- A file's [`mod` line](source-files.md) names its module. All files with the same `mod` line form one module, and they see each other's declarations as if they were one file. Order doesn't matter, within a file or across files.
- A declaration in another module is named with the module first: `geometry.area`, `geometry.Point`, `geometry.Shape.square`. That works for functions, types, traits, constants, module variables and enum cases. Without the module's name or an [import](use.md), the name isn't found: "Symbol 'area' not found in this scope".
- A module can name its own declarations the same way, as in `example.main`.
- A module isn't a value, so its name can only come before a `.`: "Cannot use modules as values".
- A module name with several parts, such as `game.physics`, makes a tree of names. `game` and `game.physics` are separate modules with their own declarations, and `game.physics` exists whether or not a module `game` does.
- Inside a module, the modules nested directly in it are named by their last part: `game` can write `physics.fall`. Nothing else is shortened. `game.physics` reaches `game`'s declarations as `game.speed`, and its sibling `game.ai` by that full name.
- A module can't have a member with the same name as a module nested in it. Both are reported: "'game.physics' is both a module and a member of 'game'".
- A local variable, parameter or declaration with the same name as a module hides the module. A name that starts with `mod.` always starts from the top of the module tree: `mod.geometry.area`.
- Another project's modules are reached by name in the same way, the standard library's under `std`, as in `std.io.printLine`. Only their `pub` declarations can be used; [Visibility](visibility.md) covers that and the `mod` visibility level.
- A module that a program and a library it uses both declare is one module. The program's files in it see the library's `pub` declarations by their plain names, as with `use geometry.*`, and a name the program declares there hides the library's declarations of that name.

## Example

```celvi group=modules file=main.ce
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	printf("%d %d\n", game.physics.fall(2), game.speed())
	val weight = game.physics.Weight.heavy
	printf("%d\n", i32(weight))
	val game = 3
	printf("%d %d\n", game, mod.game.speed())
}
```

```celvi group=modules file=game/game.ce
mod game

speed: fun -> i32 => physics.gravity * 2
```

```celvi group=modules file=game/physics.ce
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
20 20
1
3 20
```

## See also

- [Modules and visibility](../modules.md) in the guide
- [Source files](source-files.md)
- [`use`](use.md), [Visibility](visibility.md)
- [What a project is](../projects.md#what-a-project-is)
