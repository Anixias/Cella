# `atomic`

`atomic` turns one access to a place into an indivisible load, store, update or compare-and-swap, and on its own it's a memory fence.

## Forms

```forms
atomic place
atomic place = value
atomic place += value
atomic place == expected = desired
atomic ordering place
atomic ordering
atomic
```

The orderings:

```forms
relaxed
acquire
release
acquire release
```

## Rules

- The place is anything that has an address: a local or module variable, a field, an array element, `*p` for a pointer `p`, or a type's own `*` or `[]` operator. `atomic` accesses it where it is, the way `@` would find it. Constants and computed values have no place to access: "Cannot access constants atomically", "Cannot access unstored values atomically".
- `atomic` covers only the place after it: `atomic count * 2` loads `count` atomically and multiplies the result as usual. Parentheses end it, so `(atomic count) = 5` assigns to the loaded value: "Cannot assign to unstored values".
- A store, update or compare-and-swap needs a place that can be assigned, checked like a plain assignment: "Cannot reassign values", "Cannot reassign read-only parameters", "Cannot write through read-only pointers". A load works on any place. To write through an `imm[T]`, convert it to a `ptr[T]` first.
- A load's value is the value read. A store's and an update's value is the value they replaced, so a store whose value is used is an exchange; one whose value isn't used is a plain atomic store.
- An update is `+=`, `-=`, `&=`, `|=`, `^=`, `+%=` or `-%=`; others are errors, "Cannot use '*=' atomically". Which ones work depends on the type: all of them on integers, `+=` and `-=` on floats, `&=`, `|=` and `^=` on `bool`, and `+=` and `-=` with an `i32` on `char`. Others: "Cannot use '+=' atomically on 'bool'".
- Atomic `+=` and `-=` are checked for overflow like the plain operators; `+%=` and `-%=` wrap.
- `atomic *p == expected = desired` stores `desired` only if the value is `expected`, and gives a `bool` that says whether it stored. It compares bits, so a NaN matches the same NaN and `-0.0` doesn't match `0.0`. Without `= desired`, `atomic count == x` is an atomic load compared as usual.
- Without an ordering, an operation is sequentially consistent. A load takes `relaxed` or `acquire`: "Cannot use 'release' on atomic loads". A store, update or compare-and-swap takes any of them, and a store with `acquire` or `acquire release` is always an exchange. `acquire release` is written in that order. Right after `atomic`, `relaxed`, `acquire` and `release` are always orderings.
- `atomic` with an ordering and nothing after it is a fence, and `atomic` alone a sequentially consistent one. `relaxed` orders nothing: "Cannot use 'relaxed' on fences". A fence has no value: "'atomic acquire' doesn't return a value".
- The types that can be accessed atomically are integers up to 64 bits, `bool`, `char`, `f32`, `f64`, pointers, `cstr`, `ext fun` values, enums without payloads whose tag isn't `i128` or `u128`, and tagless enums over these. Records, `str`, `i128`, `u128`, enums with payloads, trait objects and `fun` values can't be: "Cannot access 'Point' values atomically".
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

	add: fun(mut self, amount: T) -> T => atomic self.value += amount
	load: fun(self) -> T => atomic acquire self.value
}

publish: fun(value: i32)
{
	message = value
	atomic release ready = true
}

main: fun
{
	publish(25)
	if atomic acquire ready
		printf("message %d\n", message)

	var owner = 0
	val first = atomic owner == 0 = 7
	val second = atomic owner == 0 = 9
	printf("%d %d %d\n", i32(first), i32(second), owner)

	var hits = Counter[u64](0)
	val previous = hits.add(3)
	hits.add(4)
	atomic
	printf("%llu %llu\n", previous, hits.load())
}
```

```output
message 25
1 0 7
0 7
```

## See also

- [Atomics](../atomics.md) in the guide
- [Memory orderings](../atomics.md#memory-orderings) in the guide
- [`@` and `*`](address.md), [`ptr` and `imm`](ptr.md), [Constraints](constraints.md)
