# `val` and `var`

`val` declares a variable that can't change after it gets its value, and `var` declares one that can.

## Forms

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

## Rules

- Assigning to a `val` after it has its value, or to any part of it such as a field or an element, is "Cannot reassign values". A `var` can be assigned and changed in place.
- A `var` that nothing changes gets the hint "'count' is never changed", from the `NeverChanged` lint, and a variable that nothing reads gets "'spare' is never used", from `UnusedLocal`.
- With a type, the value must convert to it. Without one, the variable takes the type of its value.
- A literal on its own, such as `10` or `0.5`, leaves the type open, and the variable takes it from how it's used later in the function: the type it's read as, such as a parameter's, or the type that all values assigned to it convert to. A type the literal can't become doesn't count: after `var n = 0`, `n = Id(4)` leaves `n` an `i32` and converts the `Id`. When nothing decides it, an integer literal gives `i32` and a float literal `f64`. Uses that disagree are "Cannot infer the type of 'count' from 'u16' and 'i16'", and a declaration with neither a type nor a value is "Cannot infer the type of 'total'".
- A `var` with a type and no value starts at its type's legal default, all zeros, when the type has one; each type's page says whether it does. Any other type starts uninitialized, and reading it before it's assigned is "Cannot use uninitialized values".
- A `val` with a type and no value gets it from a later assignment. Every path must assign it once before it's read: reading it first is "Cannot use uninitialized values", and assigning it again is "Cannot reassign values".
- `= undef` leaves a `var` uninitialized on purpose; see [`undef`](undef.md). A `val` can't start that way: "Cannot use 'undef' on local values".
- `_` as the name keeps the value until the end of the block without naming it, and reading it is "Cannot use '_' as a value". A block can have several.
- A declaration names a single variable: `val (a, b)` is "Expected a name after 'val'". To take a record or an enum apart, use a pattern with [`is`](is.md) or [`match`](match.md), where `val name` and `var name` bind its parts.
- A variable exists from its declaration to the end of its block. Two with the same name in one block are reported at both: "'total' is declared more than once in this scope".
- A variable in an inner block can have the same name as one outside it, with any type, and hides it until the block ends. A function's body is a block inside its parameters, so it can reuse a parameter's name. A new variable's value still sees the old name, since the new one starts after its declaration.
- A local variable hides a module-level declaration with the same name; a [`mod.` path](mod.md) still reaches it.
- Local variables can't take a [visibility](visibility.md): "Cannot use 'pvt' on local variables".
- At module level, a variable needs a type and a value: "Expected a type", "Expected '=' and an initial value". The value is set before the program starts, so it must be a [constant](const.md), "The initial value of 'seed' must be a constant", and can't be [`undef`](undef.md).
- A module-level `val` is storage that can't be written, and `@` on it gives an `imm`. A module-level `var` lives for the whole run, and any function that can see it can change it. In a type's body, `val` and `var` declare static fields.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
startingLives: val i32 = 3
joined: var i32 = 0

join: fun -> i32
{
	joined += 1
	ret joined
}

describe: fun(score: i32) -> i32
{
	val bonus: i32
	if score > 50
		bonus = 10
	else
		bonus = 0

	ret score + bonus
}

main: fun
{
	var total: i64
	total += 12
	join()
	val x = join()
	{
		val x = "inner"
		printf("%s\n", x)
	}

	printf("%lld %d %d %d\n", total, x, describe(70), startingLives)
}
```

```output
inner
12 2 80 3
```

## See also

- [Variables and constants](../variables.md) in the guide
- [Scopes](../variables.md#scopes), [Module-level variables and constants](../variables.md#module-level-variables-and-constants)
- [Static fields and constants](../methods.md#static-fields-and-constants)
- [`const`](const.md), [`undef`](undef.md), [Assignment](assignment.md)
