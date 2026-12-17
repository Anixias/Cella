# `undef`

`undef` as a local variable's initial value leaves the variable without a value on purpose, to be filled later.

## Forms

```forms
var name: Type = undef
var name = undef[Type]
var name = undef
```

## Rules

- The variable gets storage but no value, and nothing is written to it, not even zeros. This saves clearing storage that is about to be filled anyway.
- `undef` is only allowed as the initial value of a local `var`. A local `val` can't start that way, "Cannot use 'undef' on local values"; one declared with a type and no value is assigned later instead. Anywhere else, such as an argument, an assignment or an array element: "Cannot use 'undef' outside variable initializers". A module variable can't start that way: "Cannot use 'undef' on module variables", and neither can a module `val` or `const`: "Cannot use 'undef' on module values".
- `undef[Type]` names the type. A plain `undef` takes the variable's declared type, or without one, the type the variable's later uses give it: "Cannot infer the type of 'total'". When only literals are assigned to it, the first one decides as if it were the initial value, so `var n = undef` followed by `n = 5` makes an `i32`.
- The compiler follows every path through the function, and reading the variable before it's given a value is an error: "Cannot use uninitialized values". So is a value given on only some paths.
- Giving the variable a value stores it without destroying anything, since nothing was there.
- A record can be filled one field at a time. The fields already set can be used, and the record counts as a whole value once every field is set. Before that, using it whole is "Cannot use partly initialized values".
- When the scope ends, only what was given a value is destroyed.
- Taking the variable's address with `@` counts as filling it, so a function that writes through a pointer, or a loop through a pointer, can fill it. The address of an element covers the whole array, and the address of a field covers only that field.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
ext
{
	memset: fun(target: ptr, value: i32, size: usize) -> ptr
}

Pair: rec
{
	left: i32
	right: i32
}

main: fun
{
	var squares: array[i32, 4] = undef
	for i in 0..4
		squares[i] = i32(i * i)

	var cleared = undef[array[i32, 4]]
	memset(@cleared, 0, sizeOf(array[i32, 4]))

	var pair: Pair = undef
	pair.left = 3
	pair.right = pair.left * 2

	val wide: i64 = 7
	var total = undef
	total = wide
	printf("%d %d %d %d %lld\n", squares[3], cleared[2], pair.left, pair.right, total)
}
```

```output
9 0 3 6 7
```

```celvi error
~ mod example
~
take: fun(value: i32)
{
}

main: fun
{
	var count: i32 = undef
	count += 1
	take(undef)
}
```

```errors
Cannot use uninitialized values
Cannot use 'undef' outside variable initializers
```

## See also

- [undef](../variables.md#undef) in the guide
- [Filling `undef` storage](../raw-memory.md#filling-undef-storage) in the guide
- [`val` and `var`](val.md), [`own`](own.md)
