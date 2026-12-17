# Value parameters

A value parameter, `const name: Type` in a declaration's brackets, takes a compile-time integer instead of a type.

```celvi
~ mod example
~
~ use std.io.printLine
~
sum[const length: usize]: fun(values: array[i32, length]) -> i32
{
	var total = 0
	for value in values
		total += value

	ret total
}

main: fun
{
	printLine("{sum([1, 2, 3])} {sum([10, 20, 30, 40, 50])}")
}
```

```output
6 150
```

## Syntax

```forms
name[const length: usize]: fun(parameters)
Name[T, const size: usize]: rec
Name[const size: usize = value]: rec
```

```forms
name[value](arguments)
Name[Type, value]
array[Type, length]
array[Type, T.constant]
```

## Declarations

A value parameter has `const` before its name and an integer type after it. Functions, methods, records, enums, unions, traits, and `impl` blocks take value parameters, mixed with type parameters in any order.

`= value` gives a default, following the rules for [type parameters' defaults](type-parameters.md).

## Inside the declaration

A value parameter is a constant of its type. It can appear in expressions and other constants, and size an array, as in `array[i32, length]`. It can also be passed on as another generic's value argument, which needs a lossless conversion to that parameter's type.

A value parameter is not a type, and a type is not a value.

```celvi
~ mod example
~
~ use std.io.printLine
~
Stack[T, const size: usize]: rec
{
	items: array[T, size]
	count: usize

	push: fun(mut self, value: T)
	{
		self.items[self.count] = value
		self.count += 1
	}

	isFull: get(self) -> bool => self.count == size
}

main: fun
{
	var stack = Stack[i32, 2]()
	stack.push(1)
	stack.push(2)
	printLine("{stack.isFull} {sizeOf(Stack[u8, 8])}")
}
```

```output
true 16
```

In a generic argument, a value parameter must stand alone. `array[i32, length]` works, but `array[i32, length + 1]` does not. A trait constant read through a type parameter, such as `T.bytes`, can be a value argument too, standing alone in the same way, as in `array[u8, T.bytes]`.

## Value arguments

A written argument is any constant expression that fits the parameter's type, such as `capacity * 2` for a constant `capacity`. A variable is not a constant expression.

Value arguments are inferred like type arguments. They come from the arguments, such as an array's length, then from the expected type. They can also come from a type's trait implementation, as in `[T: Sized[n], const n: usize]`.

Each value gets its own compiled copy, as each type does.

```celvi
~ mod example
~
~ use std.io.printLine
~
capacity: const usize = 4

zeros[const length: usize = 3]: fun -> array[i32, length]
{
	var result: array[i32, length]
	ret result
}

main: fun
{
	val two: array[i32, 2] = zeros()
	val eight = zeros[capacity * 2]()
	printLine("{zeros().length} {two.length} {eight.length}")
}
```

```output
3 2 8
```

## Types that share a name

A position that takes a value and one that takes a type tell [same-named types](type-parameters.md) apart. `Grid[T]` and `Grid[const count: usize]` can both exist, and `Grid[3]` names the second. Two positions that both take values overlap, whatever their types.

## Diagnostics

| Message | Cause |
| --- | --- |
| Value parameters need an integer type | A value parameter has a type that is not an integer type. |
| Cannot convert type 'i32' to 'usize' | A value parameter is passed on as a value argument whose type it does not convert to without loss. |
| 'count' is not a type | A value parameter is used as a type. |
| 'i32' is not a constant | A type is given as a value argument. |
| '300' doesn't fit in 'u8' | A value argument does not fit the parameter's type. |
| 'size' is not a constant | A variable is given as a value argument. |
| Cannot use arithmetic on value parameters in generic arguments | A value parameter in a generic argument does not stand alone. |

## See also

- [Value parameters](../generics.md#value-parameters) in the guide
- [Type parameters](type-parameters.md), [Constraints](constraints.md)
- [`array`](array.md), [`const`](const.md)
- [Trait constants](../traits.md#trait-constants)
