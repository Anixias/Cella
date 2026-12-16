# `atomic`

`atomic` turns one access through a pointer into an indivisible load, store, update or compare-and-swap, and on its own it's a memory fence.

## Forms

```text
atomic *pointer
atomic *pointer = value
atomic *pointer += value
atomic *pointer == expected = desired
atomic ordering *pointer
atomic ordering
atomic
```

The orderings:

```text
relaxed
acquire
release
acquire release
```

## Rules

- `atomic` covers only the dereference after it: `atomic *p * 2` loads `*p` atomically and multiplies the result as usual. Parentheses end it, so `(atomic *p) = 5` assigns to the loaded value: "Cannot assign to unstored values".
- Something other than a dereference after `atomic` is an error: "Expected '*'". The pointer must be a `ptr[T]` or an `imm[T]`; an untyped pointer, or a type with its own `*` operator, can't be: "Cannot access values atomically through 'ptr'". Constants and computed values have no place to access: "Cannot access constants atomically", "Cannot access unstored values atomically".
- An atomic store or update works through an `imm[T]` too.
- A load's value is the value read, a store's the value stored, and an update's the new value.
- An update is `+=`, `-=`, `&=`, `|=`, `^=`, `+%=` or `-%=`; others are errors, "Cannot use '*=' atomically". Which ones work depends on the type: all of them on integers, `+=` and `-=` on floats, `&=`, `|=` and `^=` on `bool`, and `+=` and `-=` with an `i32` on `char`. Others: "Cannot use '+=' atomically on 'bool'".
- Atomic `+=` and `-=` are checked for overflow like the plain operators; `+%=` and `-%=` wrap.
- `atomic *p == expected = desired` stores `desired` only if the value is `expected`, and gives a `bool` that says whether it stored. It compares bits, so a NaN matches the same NaN and `-0.0` doesn't match `0.0`. Without `= desired`, `atomic *p == x` is an atomic load compared as usual.
- Without an ordering, an operation is sequentially consistent. A load takes `relaxed` or `acquire`, a store `relaxed` or `release`, and an update or compare-and-swap any of them: "Cannot use 'release' on atomic loads", "Cannot use 'acquire' on atomic stores". `acquire release` is written in that order.
- `atomic` with an ordering and nothing after it is a fence, and `atomic` alone a sequentially consistent one. `relaxed` orders nothing: "Cannot use 'relaxed' on fences". A fence has no value: "'atomic acquire' doesn't return a value".
- The types that can be accessed atomically are integers up to 64 bits, `bool`, `char`, `f32`, `f64`, pointers other than pointers to trait objects, `cstr`, `ext fun` values, enums without payloads whose tag isn't `i128` or `u128`, and tagless enums over these. Records, `str`, `i128`, `u128`, enums with payloads, pointers to trait objects and `fun` values can't be: "Cannot access 'Point' values atomically".
- In generic code, a type parameter needs the `atomic` constraint: "Cannot access 'T' values atomically". `T: atomic` allows loads, stores and compare-and-swap, and requires a type argument that can be accessed atomically: "'Slot' requires 'T: atomic'". An update on a `T` is checked where the function is used with a concrete type.
- A type that can be accessed atomically always copies, so `atomic` can't be combined with `drop`: "Cannot combine 'atomic' and 'drop'".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
message: var i32 = 0
ready: var bool = false

Counter[T: atomic]: rec
{
	value: T

	add: fun(self, amount: T) -> T => atomic *@self.value += amount
	load: fun(self) -> T => atomic acquire *@self.value
}

publish: fun(value: i32)
{
	message = value
	atomic release *@ready = true
}

main: fun
{
	publish(25)
	if atomic acquire *@ready
		printf("message %d\n", message)

	var owner = 0
	val first = atomic *@owner == 0 = 7
	val second = atomic *@owner == 0 = 9
	printf("%d %d %d\n", i32(first), i32(second), owner)

	val hits = Counter[u64](0)
	hits.add(3)
	hits.add(4)
	atomic
	printf("%llu\n", hits.load())
}
```

```output
message 25
1 0 7
7
```

## See also

- [Atomics](../atomics.md) in the guide
- [Memory orderings](../atomics.md#memory-orderings) in the guide
- [`@` and `*`](address.md), [`ptr` and `imm`](ptr.md), [Constraints](constraints.md)
