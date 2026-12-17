# `bool`

A `bool` is `true` or `false`, the type of every condition.

## Forms

```forms
true
false
```

## Rules

- A `bool` takes one byte, aligned to 1. The default is `false`: `bool()` gives it, and a `var` declared without a value starts with it. `bool`s can be copied.
- `!` negates. `&&` and `||` are logical and and or, and they evaluate the right side only when it decides the result. `&`, `|` and `^` always evaluate both sides; `^` is true when exactly one side is. `&=`, `|=` and `^=` assign the result back.
- `==` and `!=` compare two `bool`s. There's no ordering and no arithmetic: "No operation defined for '<' between 'bool' and 'bool'".
- The conditions of `if`, `while` and `match` guards must be `bool`s. A number or a pointer isn't true or false on its own: "Cannot convert type 'i32' to 'bool'". Compare it instead, as in `count != 0`.
- `i32(flag)` and the other integer conversions give 0 or 1. None happens on its own: "Cannot convert type 'bool' to 'i32'". Nothing converts to `bool`: "No constructor for 'bool' accepts argument of type 'i32'".
- A `match` on a `bool` with arms for `true` and `false` covers every value.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
check: fun(name: cstr, value: bool) -> bool
{
	printf("%s ", name)
	ret value
}

main: fun
{
	val a = check("first", false) && check("second", true)
	printf("-> %d\n", a)
	var b = check("first", false) | check("second", true)
	printf("-> %d\n", b)
	b ^= true
	printf("%d %d %d\n", !a, b, i32(true) + i32(a))
	val word = match a
	{
		true => "yes"
		false => "no"
	}

	printf("%s\n", word)
}
```

```output
first -> 0
first second -> 1
1 0 1
no
```

## See also

- [`bool`](../text.md#bool) in the guide
- [`if`](if.md), [`match`](match.md)
- [Operators and precedence](operators.md), [Conversions](conversions.md)
