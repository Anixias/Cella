# `modOf`

`modOf` describes a module while compiling: its name, its functions, constants, variables and types, and the modules nested in it.

```celvi group=lead file=main.ce
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	for function in modOf(shapes).functions
		printLine("{function.name}: {function.parameters.length} parameters")

	for T in modOf(shapes).types
		printLine("{typeOf(T).name}: {typeOf(T).fields.length} fields")
}
```

```celvi group=lead file=shapes.ce
mod shapes

Square: rec
{
	side: f32
}

area: fun(square: Square) -> f32 => square.side * square.side
scale: fun(square: Square, factor: f32) -> Square => Square(square.side * factor)
```

```output
area: 1 parameters
scale: 2 parameters
Square: 1 fields
```

## Syntax

```forms
modOf(module)
modOf(mod.module)
modOf(mod)
modOf(M)
modOf(module) == modOf(module)
name[M: mod]: fun
name[module]()
modOf(module).name
modOf(module).functions
modOf(module).constants
modOf(module).variables
modOf(module).types
modOf(module).modules
for name in modOf(module).variables statement
name.value
name.isWritable
for Name in modOf(module).types statement
for name in modOf(module).modules statement
```

## Descriptions

`modOf(module)` takes a module's name as code writes it, including the shortened names of nested modules and `mod.` to start from the top of the module tree. `modOf(mod)` describes the top of the tree itself. A description exists only while compiling, as with [`typeOf`](typeof.md). `name` is the module's full name. `==` and `!=` between two module descriptions tell whether they describe the same module, as a constant.

## Lists

Each list is a `for` loop's source, and each has a `length`.

- **`functions`:** the module's functions, with the members of the items of `typeOf(T).functions`: `name`, `type`, `value`, `parameters`, `typeParameters`, `isGeneric` and attributes.
- **`constants`:** the module's constants, with `name`, `type`, `value` and attributes.
- **`variables`:** the module's variables. `name.value` is the variable itself. It can be read anywhere, and changed where `name.isWritable` is known to hold, which needs a `var` that code at the loop could change.
- **`types`:** the module's records and enums without type parameters. The loop variable is the type, named like a type parameter: `typeOf(T)` describes it, and it can be used wherever a type can, as in `run[T]()` or `var value: T`.
- **`modules`:** the modules nested directly in it, in order of their names. The loop variable describes a module as `modOf` would.

A list holds what code at the loop could name, as for a type's members, along with every declaration that has an attribute. Functions, constants, variables and types are in order of their projects, libraries before the program, then of their files' paths, then of their place in a file. External functions and variables, operators and generic types aren't listed.

## Module parameters

A generic parameter with the `mod` constraint takes a module instead of a type, as in `run[M: mod]`. Its argument is a module's name, `mod` for the top of the tree, another module parameter, or the variable of a loop over `modules`. `modOf(M)` describes it, and each module it's given gets its own compiled copy, made in the project that uses it. A module parameter can't be inferred and can't be used as a type, and `mod` can't be combined with other constraints.

```celvi group=parameters file=main.ce
~ mod example
~
~ use std.io.printLine
~
Test: rec

run[M: mod]: fun
{
	for function in modOf(M).functions
	{
		if function is Test && function.type: fun[]
		{
			printLine("{modOf(M).name}.{function.name}")
			function.value()
		}
	}

	for inner in modOf(M).modules
		run[inner]()
}

main: fun
{
	run[game]()
}
```

```celvi group=parameters file=game.ce
mod game

use example.Test

#Test
starts: fun
{
}
```

```celvi group=parameters file=game/physics.ce
mod game.physics

use example.Test

#Test
falls: fun
{
}
```

```output
game.starts
game.physics.falls
```

## Attributes

Functions, constants and variables at the top of a module take attributes on the line before, and the parameters of those functions before their names. `name is Attribute binding` reads them as for a type's members.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'shapes' is not a module | `modOf` names something other than a module, such as a variable that hides it. |
| Cannot use 'modOf[shapes]' at run time | A description is stored, passed on or used as a value. |
| Cannot change 'variable.value' | A variable is changed where `isWritable` isn't known to hold. |
| 'i32' is not a module | A module parameter is given something other than a module. |
| 'game' is not a type | A type parameter is given a module. |
| 'M' is not a type | A module parameter is used as a type. |
| Cannot combine 'mod' with other constraints | A parameter has `mod` and another constraint. |
| Cannot test 'mod' | A constraint test asks for `mod`. |

## See also

- [Type metadata](../type-metadata.md#modules) in the guide
- [`typeOf`](typeof.md), [`mod`](mod.md), [Attributes](attributes.md), [Visibility](visibility.md)
