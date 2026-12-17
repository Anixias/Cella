# `val` and `var`

`val` declares a variable that cannot change after it gets its value, and `var` declares one that can.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val limit = 3
	var total = 0
	for i in 1..=limit
		total += i

	printLine("{limit} {total}")
}
```

```output
3 6
```

## Syntax

```forms
val name = value
val name: Type = value
val name: Type

var name = value
var name: Type = value
var name: Type
```

```forms
name: val Type = value
name: var Type = value
```

## Changing values

A `var` can be assigned and changed in place. A `val` cannot be assigned after it has its value, and neither can any part of it, such as a field or an element.

A `var` that nothing changes gets a hint from the `NeverChanged` lint, and a variable that nothing reads gets one from the `UnusedLocal` lint.

## Types

With a type, the value must convert to it. Without one, the variable takes the type of its value.

A literal on its own, such as `10` or `0.5`, leaves the type open. The variable then takes the type it is read as later in the function, such as a parameter's, or the type that all values assigned to it convert to. A type the literal cannot become does not count, so after `var n = 0`, `n = Id(4)` leaves `n` an `i32` and converts the `Id`.

```celvi
~ mod example
~
~ use std.io.printLine
~
half: fun(value: u8) -> u8 => value / 2

main: fun
{
	val count = 200
	printLine("{half(count)}")
}
```

```output
100
```

When nothing decides it, an integer literal gives `i32` and a float literal `f64`. Uses that disagree are an error, and so is a declaration with neither a type nor a value.

## Starting without a value

A `var` with a type and no value starts at its type's legal default, all zeros, when the type has one. Each type's page says whether it does. A `var` of any other type starts uninitialized and cannot be read before it is assigned.

A `val` with a type and no value gets it from a later assignment. Every path must assign it once before it is read.

```celvi
~ mod example
~
~ use std.io.printLine
~
bonus: fun(score: i32) -> i32
{
	val extra: i32
	if score > 50
		extra = 10
	else
		extra = 0

	ret score + extra
}

main: fun
{
	var total: i64
	total += 12
	printLine("{total} {bonus(70)}")
}
```

```output
12 80
```

`= undef` leaves a `var` uninitialized on purpose, as [`undef`](undef.md) describes. A `val` cannot start that way.

## Names and scopes

A variable exists from its declaration to the end of its block. Two variables in one block cannot share a name, and both are reported.

A variable in an inner block can have the same name as one outside it, with any type, and hides it until the block ends. A function's body is a block inside its parameters, so it can reuse a parameter's name. A new variable's value still sees the old name, since the new one starts after its declaration.

```celvi
~ mod example
~
~ use std.io.printLine
~
double: fun(value: i32) -> i32
{
	val value = value * 2
	ret value
}

main: fun
{
	val x = double(4)
	{
		val x = "inner"
		printLine("{x}")
	}

	printLine("{x}")
}
```

```output
inner
8
```

A local variable hides a module-level declaration with the same name, and a [`mod.` path](mod.md) still reaches it. Local variables cannot take a [visibility](visibility.md).

A variable named `_` keeps its value until the end of the block without naming it, and cannot be read. A block can have several.

A declaration names a single variable. A record or an enum is taken apart with a pattern in [`is`](is.md) or [`match`](match.md), where `val name` and `var name` bind its parts.

## Module-level variables

At module level, a variable needs a type and a value. The value is set before the program starts, so it must be a [constant](const.md), and it cannot be [`undef`](undef.md).

A module-level `val` is storage that cannot be written, and `@` on it gives an `imm`. A module-level `var` lives for the whole run, and any function that can see it can change it. In a type's body, `val` and `var` declare static fields.

```celvi
~ mod example
~
~ use std.io.printLine
~
startingLives: val i32 = 3
joined: var i32 = 0

join: fun -> i32
{
	joined += 1
	ret joined
}

main: fun
{
	join()
	printLine("{join()} {startingLives}")
}
```

```output
2 3
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot reassign values | A `val`, or a part of it, is assigned after it has its value. |
| 'count' is never changed | Nothing changes a `var`. This is a hint. |
| 'spare' is never used | Nothing reads a variable. This is a hint. |
| Cannot infer the type of 'count' from 'u16' and 'i16' | The uses of a variable whose value is a literal disagree on its type. |
| Cannot infer the type of 'total' | A declaration has neither a type nor a value. |
| Cannot use uninitialized values | A variable is read before it is assigned. |
| Cannot use 'undef' on local values | A `val` starts with `undef`. |
| Cannot use '_' as a value | A variable named `_` is read. |
| Expected a name after 'val' | A declaration names more than one variable, as in `val (a, b)`. |
| 'total' is declared more than once in this scope | Two variables in one block share a name. |
| Cannot use 'pvt' on local variables | A local variable has a visibility. |
| Expected a type | A module-level variable has no type. |
| Expected '=' and an initial value | A module-level variable has no value. |
| The initial value of 'seed' must be a constant | A module-level variable's value is not a constant. |

## See also

- [Variables and constants](../variables.md) in the guide
- [Scopes](../variables.md#scopes), [Module-level variables and constants](../variables.md#module-level-variables-and-constants)
- [Static fields and constants](../methods.md#static-fields-and-constants)
- [`const`](const.md), [`undef`](undef.md), [Assignment](assignment.md)
