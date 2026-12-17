# `bool`

A `bool` is `true` or `false`, the type of every condition.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val count = 3
	val inRange = count > 0 && count < 10
	if inRange
		printLine("{inRange} {!inRange}")
}
```

```output
true false
```

## Syntax

```forms
true
false
```

## Representation

A `bool` takes one byte, aligned to 1. It copies.

The default is `false`. `bool()` gives it, and a `var` declared without a value starts with it.

## Operators

`!` negates. `&&` and `||` are logical and and or, and they evaluate the right side only when it decides the result. `&`, `|`, and `^` always evaluate both sides. `^` is true when exactly one side is. `&=`, `|=`, and `^=` assign the result back.

```celvi
~ mod example
~
~ use std.io.print
~ use std.io.printLine
~
check: fun(name: str, value: bool) -> bool
{
	print("{name} ")
	ret value
}

main: fun
{
	val both = check("first", false) && check("second", true)
	printLine("-> {both}")
	var either = check("first", false) | check("second", true)
	printLine("-> {either}")
	either ^= true
	printLine("{either}")
}
```

```output
first -> false
first second -> true
false
```

`==` and `!=` compare two `bool`s. A `bool` has no ordering and no arithmetic.

## Conditions

The conditions of `if`, `while`, and `match` guards must be `bool`s. A number or a pointer is not true or false on its own, so a condition compares it, as in `count != 0`.

A `match` on a `bool` with arms for `true` and `false` covers every value.

## Conversions

`i32(flag)` and the other integer conversions give 0 or 1. None of them happens on its own. Nothing converts to `bool`.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val flag = true
	val word = match flag
	{
		true => "yes"
		false => "no"
	}

	printLine("{i32(flag) + i32(!flag)} {word}")
}
```

```output
1 yes
```

## Diagnostics

| Message | Cause |
| --- | --- |
| No operation defined for '<' between 'bool' and 'bool' | Two `bool`s are ordered or used in arithmetic. |
| Cannot convert type 'i32' to 'bool' | A number is used as a condition. |
| Cannot convert type 'bool' to 'i32' | A `bool` is used as an integer without a conversion. |
| No constructor for 'bool' accepts argument of type 'i32' | An integer is converted to `bool`. |

## See also

- [`bool`](../text.md#bool) in the guide
- [`if`](if.md), [`match`](match.md)
- [Operators and precedence](operators.md), [Conversions](conversions.md)
