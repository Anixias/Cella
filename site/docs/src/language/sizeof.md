# `sizeOf`, `alignOf` and `nameOf`

`sizeOf` and `alignOf` give the size and alignment of a type in bytes. `nameOf` gives a declaration's name as a string.

```celvi
~ mod example
~
~ use std.io.printLine
~
Mixed: rec
{
	flag: bool
	count: u16
	total: f64
}

main: fun
{
	printLine("{nameOf(Mixed)}: {sizeOf(Mixed)} bytes, aligned to {alignOf(Mixed)}")
}
```

```output
Mixed: 16 bytes, aligned to 8
```

## Syntax

```forms
sizeOf(Type)
sizeOf(value)
alignOf(Type)
alignOf(value)
nameOf(name)
nameOf(name.name)
```

## Size and alignment

`sizeOf` and `alignOf` take a type or an expression. For an expression they use its type, and the expression is not run.

Their result is a `usize` constant, so it can size an array, set a `const`, and be used as a value argument. Like any `usize`, it does not convert on its own to a narrower type such as `i32`. In a generic function, `sizeOf(T)` is a constant in each instance.

`never` has no size, and neither has a call that returns nothing.

```celvi
~ mod example
~
~ use std.io.printLine
~
slots: const usize = sizeOf(u64) / sizeOf(u16)

place[T]: fun(offset: usize) -> usize => (offset + alignOf(T) - 1) / alignOf(T) * alignOf(T)

main: fun
{
	var bytes: array[u8, sizeOf(u64)]
	val value: u16 = 7
	printLine("{slots} {bytes.length} {sizeOf(value)} {place[i32](5)} {place[f64](5)}")
}
```

```output
4 8 2 8 8
```

## Trait objects

For the value behind a trait object, as in `sizeOf(*shape)` with a `shape: dyn[Shape]`, they give the size and alignment of that value, found when the program runs. `sizeOf(shape)` is the trait object's own 16 bytes.

## Names

`nameOf` takes a name or a path of names. It gives the last name as it is written, without its qualifiers or type arguments: `nameOf(geometry.area)` is `"area"`, and `nameOf(Option[i32].none)` is `"none"`.

It takes anything with a name: a module, type, function, variable, parameter, field, method, property, enum case, or label, and `self`.

The result is a constant string, usable as a `str` or a `cstr`. It can be joined with `+` and used in the holes of a constant string.

`nameOf` only looks the name up. Inside a type, its members and cases can be named on their own, as in `nameOf(length)`, even where using them would need a receiver. The name of an overloaded function needs no type to pick an overload.

The name must exist and be visible where `nameOf` is written.

```celvi
~ mod example
~
~ use std.io.printLine
~
Mixed: rec
{
	flag: bool
	total: f64

	describe: fun -> str => nameOf(total) + " of " + nameOf(Mixed)
}

main: fun
{
	val value = 7
	printLine("{Mixed.describe()}, {nameOf(value)}")
}
```

```output
total of Mixed, value
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot convert type 'usize' to 'i32' | A size or an alignment is used as a narrower integer type. |
| 'never' can only be a return type | `sizeOf` or `alignOf` is given `never`. |
| 'greet' doesn't return a value | `sizeOf` or `alignOf` is given a call that returns nothing. |
| Expected a name | `nameOf` is given something other than a name or a path of names. |
| Type 'Point' has no member 'z' | `nameOf` names something that does not exist. |
| 'secret' is private to its type | `nameOf` names something that is not visible where it is written. |

## See also

- [`sizeOf` and `alignOf`](../raw-memory.md#sizeof-and-alignof) and [`nameOf`](../text.md#nameof) in the guide
- [Integers](integers.md), [`const`](const.md), [Templates](templates.md)
