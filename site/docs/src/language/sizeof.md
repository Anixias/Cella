# `sizeOf`, `alignOf` and `nameOf`

`sizeOf` and `alignOf` give the size and alignment of a type in bytes, and `nameOf` gives a declaration's name as a string.

## Forms

```text
sizeOf(Type)
sizeOf(value)
alignOf(Type)
alignOf(value)
nameOf(name)
nameOf(name.name)
```

## Rules

- `sizeOf` and `alignOf` take a type or an expression. For an expression they use its type, and the expression isn't run.
- Their result is a `usize` constant, so it can size an array, set a `const` and be used as a value argument. Like any `usize`, it doesn't convert on its own to a narrower type such as `i32`: "Cannot convert type 'usize' to 'i32'". In a generic function, `sizeOf(T)` is a constant in each instance.
- For a value behind a pointer to a trait object, as in `sizeOf(*shape)` with a `shape: imm[dyn[Shape]]`, they give the size and alignment of the value the pointer points to, found when the program runs. A trait object type on its own has no size: "Cannot use 'dyn[Shape]' by value".
- `never` has no size, "'never' can only be a return type", and neither has a call that returns nothing: "'greet' doesn't return a value".
- `nameOf` takes a name or a path of names, and gives the last name as it's written, without its qualifiers or type arguments: `nameOf(geometry.area)` is `"area"`, `nameOf(Option[i32].none)` is `"none"`. Anything else: "Expected a name".
- It takes anything with a name: a module, type, function, variable, parameter, field, method, property, enum case or label, and `self`.
- The result is a constant string, usable as a `str` or a `cstr`, joinable with `+` and usable in the holes of a constant string.
- `nameOf` only looks the name up, so inside a type its members and cases can be named on their own, as in `nameOf(length)`, even where using them would need a receiver. The name of an overloaded function needs no type to pick an overload.
- The name must exist, "Type 'Point' has no member 'z'", and be visible where `nameOf` is written: "'secret' is private to its type".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Mixed: rec
{
	flag: bool
	count: u16
	total: f64

	describe: fun -> cstr => nameOf(total) + " of " + nameOf(Mixed)
}

slots: const usize = sizeOf(Mixed) / alignOf(Mixed)

place[T]: fun(offset: usize) -> usize => (offset + alignOf(T) - 1) / alignOf(T) * alignOf(T)

main: fun
{
	var bytes: array[u8, sizeOf(u64)]
	val value: u16 = 7
	printf("%zu %zu %zu %zu\n", sizeOf(Mixed), alignOf(Mixed), sizeOf(value), bytes.length)
	printf("%zu %zu %zu\n", slots, place[i32](5), place[f64](5))
	printf("%s, %s\n", Mixed.describe(), nameOf(value))
}
```

```output
16 8 2 8
2 8 8
total of Mixed, value
```

## See also

- [`sizeOf` and `alignOf`](../raw-memory.md#sizeof-and-alignof) and [`nameOf`](../text.md#nameof) in the guide
- [Integers](integers.md), [`const`](const.md), [Templates](templates.md)
