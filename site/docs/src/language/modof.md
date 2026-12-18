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

	for type in modOf(shapes).types
		printLine("{type.name}: {type.fields.length} fields")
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
modOf(module).name
modOf(module).functions
modOf(module).constants
modOf(module).variables
modOf(module).types
modOf(module).modules
for name in modOf(module).variables statement
name.value
name.isWritable
for name in modOf(module).types statement
for name in modOf(module).modules statement
```

## Descriptions

`modOf(module)` takes a module's name as code writes it, including the shortened names of nested modules and `mod.` to start from the top of the module tree. `modOf(mod)` describes the top of the tree itself. A description exists only while compiling, as with [`typeOf`](typeof.md). `name` is the module's full name.

## Lists

Each list is a `for` loop's source, and each has a `length`.

- **`functions`:** the module's functions, with the members of the items of `typeOf(T).functions`: `name`, `type`, `value`, `parameters`, `typeParameters`, `isGeneric` and attributes.
- **`constants`:** the module's constants, with `name`, `type`, `value` and attributes.
- **`variables`:** the module's variables. `name.value` is the variable itself. It can be read anywhere, and changed where `name.isWritable` is known to hold, which needs a `var` that code at the loop could change.
- **`types`:** the module's records and enums without type parameters. The loop variable describes a type as `typeOf` would.
- **`modules`:** the modules nested directly in it, in order of their names. The loop variable describes a module as `modOf` would.

A list holds only what code at the loop could name, as for a type's members. Functions, constants, variables and types are in order of their projects, libraries before the program, then of their files' paths, then of their place in a file. External functions and variables, operators and generic types aren't listed.

## Attributes

Functions, constants and variables at the top of a module take attributes on the line before, and the parameters of those functions before their names. `name is Attribute binding` reads them as for a type's members.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'shapes' is not a module | `modOf` names something other than a module, such as a variable that hides it. |
| Cannot use 'modOf[shapes]' at run time | A description is stored, passed on or used as a value. |
| Cannot change 'variable.value' | A variable is changed where `isWritable` isn't known to hold. |

## See also

- [Type metadata](../type-metadata.md#modules) in the guide
- [`typeOf`](typeof.md), [`mod`](mod.md), [Attributes](attributes.md), [Visibility](visibility.md)
