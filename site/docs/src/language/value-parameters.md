# Value parameters

A value parameter, `const name: Type` in a declaration's brackets, takes a compile-time integer instead of a type.

## Forms

```forms
name[const length: usize]: fun(parameters)
Name[T, const size: usize]: rec
Name[const size: usize = value]: rec
```

Value arguments, written or inferred:

```forms
name[value](arguments)
Name[Type, value]
array[Type, length]
array[Type, T.constant]
```

## Rules

- A value parameter is declared with `const` before its name and an integer type after it. Any other type is an error: "Value parameters need an integer type".
- Functions, methods, records, enums, unions, traits and `impl` blocks take value parameters, mixed with type parameters in any order.
- Inside the declaration it's a constant of its type. It can appear in expressions and other constants, size an array, as in `array[i32, length]`, or be passed on as another generic's value argument, which needs a lossless conversion to that parameter's type: "Cannot convert type 'i32' to 'usize'".
- It isn't a type, and a type isn't a value: "'count' is not a type", "'i32' is not a constant".
- A written argument is any constant expression that fits the parameter's type, such as `capacity * 2` for a constant `capacity`: "'300' doesn't fit in 'u8'". A variable isn't one: "'size' is not a constant".
- In a generic argument, a value parameter must stand alone: `array[i32, length]` works, but `array[i32, length + 1]` doesn't: "Cannot use arithmetic on value parameters in generic arguments".
- Value arguments are inferred like type arguments: from the arguments, such as an array's length, then from the expected type, or from a type's trait implementation, as in `[T: Sized[n], const n: usize]`.
- Each value gets its own compiled copy, as each type does.
- `= value` gives a default, following the rules for [type parameters' defaults](type-parameters.md).
- A trait constant read through a type parameter, such as `T.bytes`, can be a value argument too, standing alone like a value parameter: `array[u8, T.bytes]`.
- A position that takes a value and one that takes a type tell [same-named types](type-parameters.md) apart, so `Grid[T]` and `Grid[const count: usize]` can both exist, and `Grid[3]` names the second. Two positions that both take values overlap, whatever their types.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
capacity: const usize = 4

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

sum[const length: usize]: fun(values: array[i32, length]) -> i32
{
	var total = 0
	for value in values
		total += value

	ret total
}

zeros[const length: usize = 3]: fun -> array[i32, length]
{
	var result: array[i32, length]
	ret result
}

main: fun
{
	var small = Stack[i32, 2]()
	small.push(1)
	small.push(2)
	val large = Stack[f64, capacity * 2]()
	printf("%d %d %zu\n", small.isFull, large.isFull, sizeOf(Stack[u8, 8]))
	val two: array[i32, 2] = zeros()
	printf("%d %d %zu %zu\n", sum([1, 2, 3]), sum([10, 20, 30, 40, 50]), zeros().length, two.length)
}
```

```output
1 0 16
6 150 3 2
```

```celvi error
~ mod example
~
grow[const length: usize]: fun(values: array[i32, length]) -> array[i32, length + 1] => [0]

Ratio[const scale: f64]: rec
{
	value: i32
}

Small[const count: u8]: rec
{
	items: array[i32, count]
}

main: fun
{
	val size: u8 = 4
	val a = Small[300]()
	val b = Small[size]()
	val c = Small[i32]()
}
```

```errors
Cannot use arithmetic on value parameters in generic arguments
Value parameters need an integer type
'300' doesn't fit in 'u8'
'size' is not a constant
'i32' is not a constant
```

## See also

- [Value parameters](../generics.md#value-parameters) in the guide
- [Type parameters](type-parameters.md), [Constraints](constraints.md)
- [`array`](array.md), [`const`](const.md)
- [Trait constants](../traits.md#trait-constants)
