# `atomic`

`atomic` turns one access to a place into an indivisible load, store, update, or compare-and-swap. On its own, it is a memory fence.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var count = 0
	atomic count += 5
	val previous = atomic count = 9
	printLine("{previous} {atomic count}")
}
```

```output
5 9
```

## Syntax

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

## Places

The place is anything that has an address: a local or module variable, a field, an array element, `*p` for a pointer `p`, or a type's own `*` or `[]` operator. `atomic` accesses it where it is, the way `@` would find it. Constants and computed values have no place to access.

`atomic` covers only the place after it. `atomic count * 2` loads `count` atomically and multiplies the result as usual. Parentheses end it, so `(atomic count) = 5` assigns to the loaded value, which is an error.

A store, an update, or a compare-and-swap needs a place that can be assigned, checked like a plain assignment. A load works on any place. Writing through an `imm[T]` needs a conversion to a `ptr[T]` first.

## Loads, stores, and updates

A load's value is the value read. A store's and an update's value is the value they replaced. A store whose value is used is an exchange, and one whose value is not used is a plain atomic store.

An update is `+=`, `-=`, `&=`, `|=`, `^=`, `+%=`, or `-%=`. Which ones work depends on the type.

| Type | Updates |
| --- | --- |
| integers | all of them |
| floats | `+=` and `-=` |
| `bool` | `&=`, `\|=`, and `^=` |
| `char` | `+=` and `-=` with an `i32` |

Atomic `+=` and `-=` are checked for overflow like the plain operators. `+%=` and `-%=` wrap.

## Compare-and-swap

`atomic *p == expected = desired` stores `desired` only if the value is `expected`, and gives a `bool` that says whether it stored. It compares bits, so a NaN matches the same NaN and `-0.0` does not match `0.0`.

Without `= desired`, `atomic count == x` is an atomic load compared as usual.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var owner = 0
	val first = atomic owner == 0 = 7
	val second = atomic owner == 0 = 9
	printLine("{first} {second} {owner}")
}
```

```output
true false 7
```

## Orderings

Without an ordering, an operation is sequentially consistent. A load takes `relaxed` or `acquire`. A store, an update, or a compare-and-swap takes any of them, and a store with `acquire` or `acquire release` is always an exchange.

`acquire release` is written in that order. Right after `atomic`, `relaxed`, `acquire`, and `release` are always orderings.

```celvi
~ mod example
~
~ use std.io.printLine
~
message: var i32 = 0
ready: var bool = false

publish: fun(value: i32)
{
	message = value
	atomic release ready = true
}

main: fun
{
	publish(25)
	if atomic acquire ready
		printLine("message {message}")
}
```

```output
message 25
```

## Fences

`atomic` with an ordering and nothing after it is a fence, and `atomic` alone is a sequentially consistent one. `relaxed` orders nothing and cannot make a fence. A fence has no value.

## Types

These types can be accessed atomically: integers up to 64 bits, `bool`, `char`, `f32`, `f64`, pointers, `cstr`, `ext fun` values, enums without payloads whose tag is not `i128` or `u128`, and tagless enums over these.

Records, `str`, `i128`, `u128`, enums with payloads, trait objects, and `fun` values cannot be.

## Generic code

In generic code, a type parameter needs the `atomic` constraint. `T: atomic` allows loads, stores, and compare-and-swap, and requires a type argument that can be accessed atomically. An update on a `T` is checked where the function is used with a concrete type.

A type that can be accessed atomically always copies, so the `atomic` constraint cannot be combined with `drop`.

```celvi
~ mod example
~
~ use std.io.printLine
~
Counter[T: atomic]: rec
{
	value: T

	add: fun(mut self, amount: T) -> T => atomic self.value += amount
	load: fun(self) -> T => atomic acquire self.value
}

main: fun
{
	var hits = Counter[u64](0)
	val previous = hits.add(3)
	hits.add(4)
	printLine("{previous} {hits.load()}")
}
```

```output
0 7
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot access constants atomically | The place is a constant. |
| Cannot access unstored values atomically | The place is a computed value. |
| Cannot assign to unstored values | A parenthesized atomic load is assigned to. |
| Cannot reassign values | A store, update, or compare-and-swap targets a `val`. |
| Cannot reassign read-only parameters | A store, update, or compare-and-swap targets a read-only parameter. |
| Cannot write through read-only pointers | A store, update, or compare-and-swap goes through an `imm`. |
| Cannot use '*=' atomically | The update is not one of the atomic ones. |
| Cannot use '+=' atomically on 'bool' | The update does not work on the place's type. |
| Cannot use 'release' on atomic loads | A load has an ordering other than `relaxed` or `acquire`. |
| Cannot use 'relaxed' on fences | A fence is `relaxed`. |
| 'atomic acquire' doesn't return a value | A fence is used as a value. |
| Cannot access 'Point' values atomically | The place's type cannot be accessed atomically. |
| Cannot access 'T' values atomically | A type parameter without `T: atomic` is accessed atomically. |
| 'Slot' requires 'T: atomic' | A type argument for `T: atomic` cannot be accessed atomically. |
| Cannot combine 'atomic' and 'drop' | A constraint list has both `atomic` and `drop`. |

## See also

- [Atomics](../atomics.md) in the guide
- [Memory orderings](../atomics.md#memory-orderings) in the guide
- [`@` and `*`](address.md), [`ptr` and `imm`](ptr.md), [Constraints](constraints.md)
