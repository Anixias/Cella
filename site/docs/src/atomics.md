# Atomics

An atomic operation reads or changes a value in memory as one indivisible step. When several threads use the same value, an atomic operation never sees half of another thread's write and never loses another thread's update. Celvi has no atomic types. Instead, the `atomic` keyword goes in front of a place, such as a variable, a field or a pointer dereference, and turns that one access into an atomic load, store, update or compare-and-swap. Atomic types such as a counter or a flag are ordinary records built on top of it.

The examples in this chapter run on one thread, so their output is the same every time. The operations behave the same way when other threads use the memory at the same time.

## Loads and stores

`atomic place` reads a place atomically, and `atomic place = v` writes it:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
ready: var bool = false
total: var i32 = 0

main: fun
{
	atomic total = 42
	atomic ready = true
	if atomic ready
		printf("total %d\n", atomic total)
}
```

```output
total 42
```

The place can be anything that has an address: a local or module variable, a field, an array element, `*p` for a pointer `p`, or a type's own `*` or `[]` operator. `atomic` accesses the place where it is, the way `@` would find it:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Stats: rec
{
	hits: i32
	misses: i32
}

main: fun
{
	var stats = Stats(0, 0)
	var slots = [0, 0, 0]
	val p = @stats
	atomic stats.hits = 3
	atomic slots[1] = 5
	atomic p.misses = 2
	printf("%d %d %d\n", atomic stats.hits, atomic slots[1], atomic *@stats.misses)
}
```

```output
3 5 2
```

The keyword covers only the place after it, so `atomic count * 2` loads `count` atomically and then multiplies the result as usual.

A store gives back the value it replaced, which makes it an atomic exchange. When nothing uses that value, the store is a plain atomic store:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	var owner = 1
	val previous = atomic owner = 2
	printf("%d %d\n", previous, owner)
}
```

```output
1 2
```

Constants and computed values have no place to access:

```celvi error
~ mod example
~
limit: const i32 = 3

five: fun -> i32 => 5

main: fun
{
	val a = atomic limit
	val b = atomic five()
}
```

```errors
Cannot access constants atomically
Cannot access unstored values atomically
```

## Writable places

A store, update or compare-and-swap writes the place, so the place has to be one that can be assigned. A `val`, the fields of `self` in a method that takes a plain `self`, and anything reached through an `imm[T]` can only be loaded:

```celvi error
~ mod example
~
Counter: rec
{
	value: i32

	bump: fun(self) -> i32 => atomic self.value += 1
}

main: fun
{
	val fixed = 6
	atomic fixed = 7
	var count = 1
	val view: imm[i32] = @count
	atomic *view += 1
	val seen = atomic *view
}
```

```errors
Cannot reassign read-only parameters
Cannot reassign values
Cannot write through read-only pointers
```

These are the same errors a plain assignment gives. To write through an `imm[T]` on purpose, convert it to a `ptr[T]` first: `atomic *ptr[i32](view) += 1`.

## Updates

A compound assignment after `atomic` reads the value, combines it and writes the result back in one step. Like a store, its value is the value before the update:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	var count = 10
	val a = atomic count += 5
	val b = atomic count -= 3
	val c = atomic count &= 0b1100
	val d = atomic count |= 0b0001
	val e = atomic count ^= 0b1000
	printf("%d %d %d %d %d %d\n", a, b, c, d, e, count)
}
```

```output
10 15 12 12 13 5
```

The operators that can be atomic are `+=`, `-=`, `&=`, `|=`, `^=` and the wrapping `+%=` and `-%=`. Others, such as `*=` and `<<=`, are errors:

```celvi error
~ mod example
~
main: fun
{
	var count = 3
	atomic count *= 2
	atomic count <<= 1
}
```

```errors
Cannot use '*=' atomically
Cannot use '<<=' atomically
```

Which operators work depends on the type:

| Type | Atomic operators |
| --- | --- |
| integers | `+=`, `-=`, `&=`, `|=`, `^=`, `+%=`, `-%=` |
| `f32`, `f64` | `+=`, `-=` |
| `bool` | `&=`, `|=`, `^=` |
| `char` | `+=` and `-=` with an `i32` |

```celvi error
~ mod example
~
main: fun
{
	var flag = true
	atomic flag += true
	var scale = 1.5
	atomic scale &= 2.0
}
```

```errors
Cannot use '+=' atomically on 'bool'
Cannot use '&=' atomically on 'f64'
```

Atomic `+=` and `-=` on integers and `char` are checked for overflow like the plain operators, and `+%=` and `-%=` wrap. [Checks and panics](panics.md#turning-checks-on-and-off) covers when overflow checks run:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	var small: u8 = 250
	atomic small +%= 10
	printf("%d\n", small)
	var letter = 'a'
	atomic letter += 2
	printf("%c\n", atomic letter)
	atomic small -= 5
}
```

```output
4
c
Panic at main.ce:16:2: subtraction overflow
```

## Compare and swap

`atomic place == expected = desired` stores `desired` only if the value is `expected` at that moment. Its value is a `bool` that says whether it stored:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	var owner = 0
	val first = atomic owner == 0 = 7
	val second = atomic owner == 0 = 9
	printf("%d %d %d\n", i32(first), i32(second), owner)
}
```

```output
1 0 7
```

The first swap finds `0` and stores `7`. The second finds `7`, so it leaves the value alone and gives `false`.

The usual pattern for an update that has no atomic operator is a loop: load the value, compute the new one, and try to swap it in. If another thread changed the value in between, the swap fails and the loop tries again:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
largest: var i32 = 0

record: fun(value: i32)
{
	loop
	{
		val seen = atomic relaxed largest
		if value <= seen
			ret
		if atomic largest == seen = value
			ret
	}
}

main: fun
{
	record(4)
	record(9)
	record(2)
	printf("%d\n", largest)
}
```

```output
9
```

Compare-and-swap compares bit patterns, not values, so for floats a NaN matches the same NaN, and `-0.0` doesn't match `0.0`:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	var negative = -0.0
	val swapped = atomic negative == 0.0 = 1.0
	printf("%d %.1f\n", i32(swapped), negative)
}
```

```output
0 -0.0
```

Without `= desired`, `==` is an ordinary comparison: `atomic count == 7` loads `count` atomically and compares it with `7`. Parentheses end the atomic expression, so `(atomic target) = 5` isn't a store but an assignment to the loaded value, which is an error:

```celvi error
~ mod example
~
target: var i32 = 1

main: fun
{
	(atomic target) = 5
}
```

```errors
Cannot assign to unstored values
```

## Memory orderings

On its own, an atomic operation only guarantees that the access itself is indivisible. A memory ordering also says how the operation orders the thread's other reads and writes, which is what makes a value written by one thread safe to read in another. The ordering goes between `atomic` and the place:

| Ordering | Meaning |
| --- | --- |
| none | Sequentially consistent: every thread sees all such operations in one order. |
| `relaxed` | Only the access itself is atomic; nothing else is ordered. |
| `acquire` | Reads and writes after the operation can't move before it. |
| `release` | Reads and writes before the operation can't move after it. |
| `acquire release` | Both. |

The typical pair is a `release` store that publishes data and an `acquire` load that sees it. A thread that reads `ready` as `true` with an acquire load also sees every write the other thread made before its release store:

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

publish: fun(value: i32)
{
	message = value
	atomic release ready = true
}

consume: fun -> i32
{
	if atomic acquire ready
		ret message
	ret -1
}

main: fun
{
	printf("%d\n", consume())
	publish(25)
	printf("%d\n", consume())
}
```

```output
-1
25
```

Loads take `relaxed` or `acquire`. Stores, updates and compare-and-swap take any of them; a store with `acquire` or `acquire release` reads the value it replaces, so it is always an exchange. With no ordering, every operation is sequentially consistent, the strongest and safest choice. A load with `release` is an error:

```celvi error
~ mod example
~
main: fun
{
	var count = 1
	val a = atomic release count
	val b = atomic acquire release count
}
```

```errors
Cannot use 'release' on atomic loads
Cannot use 'acquire release' on atomic loads
```

`acquire release` is always written in that order. Right after `atomic`, `relaxed`, `acquire` and `release` are always orderings, never names of places.

## Fences

`atomic` with an ordering and nothing after it is a fence: it orders the thread's memory accesses around it without accessing anything itself. `atomic` alone is a sequentially consistent fence:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
data: var i32 = 0
flag: var bool = false

main: fun
{
	data = 7
	atomic release
	atomic relaxed flag = true
	if atomic relaxed flag
	{
		atomic acquire
		printf("%d\n", data)
	}

	atomic acquire release
	atomic
}
```

```output
7
```

A fence is a statement. `relaxed` orders nothing, so it can't be a fence:

```celvi error
~ mod example
~
main: fun
{
	atomic relaxed
	val fence = atomic acquire
}
```

```errors
Cannot use 'relaxed' on fences
'atomic acquire' doesn't return a value
```

## Which types can be atomic

These types can be accessed atomically:

- integers up to 64 bits, `bool` and `char`
- `f32` and `f64`
- typed and untyped pointers, but not trait objects
- `cstr` and `ext fun` values
- enums without payloads, unless their tag is `i128` or `u128`
- tagless enums (`enum match`) over one of the types above

Records, `str`, `i128`, `u128`, enums with payloads, trait objects and `fun` values can't be:

```celvi error
~ mod example
~
Point: rec
{
	x: i32
	y: i32
}

main: fun
{
	var point = Point(1, 2)
	val a = atomic point
	var text = "hi"
	val b = atomic text
	var big: i128 = 1
	val c = atomic big
}
```

```errors
Cannot access 'Point' values atomically
Cannot access 'str' values atomically
Cannot access 'i128' values atomically
```

Loads, stores and compare-and-swap work on every type in the list. Pointers swap like any other value:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Phase: enum
{
	idle
	running
	done
}

main: fun
{
	var phase = Phase.idle
	val started = atomic phase == Phase.idle = Phase.running
	printf("%d %d\n", i32(started), i32(atomic phase))

	var first = 1
	var second = 2
	var current = @first
	atomic current == @first = @second
	printf("%d\n", *current)
}
```

```output
1 1
2
```

## Generic code and `T: atomic`

In a generic function or type, `atomic` works on a `T` only when `T` has the `atomic` constraint. Without it, the body is rejected:

```celvi error
~ mod example
~
Slot[T]: rec
{
	value: T

	load: fun(self) -> T => atomic self.value
}

main: fun
{
}
```

```errors
Cannot access 'T' values atomically
```

With `T: atomic`, every type argument must be a type that can be accessed atomically:

```celvi error
~ mod example
~
Slot[T: atomic]: rec
{
	value: T

	load: fun(self) -> T => atomic acquire self.value
}

Point: rec
{
	x: i32
}

main: fun
{
	val points = Slot[Point](Point(1))
	val wide = Slot[i128](1)
}
```

```errors
'Slot' requires 'T: atomic'
'Slot' requires 'T: atomic'
```

Each error has a note that says why, such as "'Point' can't be accessed atomically".

`T: atomic` allows loads, stores and compare-and-swap. Updates depend on the type, so they're checked where the function is used with a concrete type. A call that would apply an update to a type that doesn't support it is an error at the call:

```celvi error
~ mod example
~
bump[T: atomic]: fun(target: ptr[T], amount: T) -> T => atomic *target += amount

main: fun
{
	var count = 1
	bump(@count, 2)
	var flag = false
	bump(@flag, true)
}
```

```errors
Cannot use '+=' atomically on 'bool'
```

A value that can be accessed atomically can always be copied, so `T: atomic` can't be combined with `drop`:

```celvi error
~ mod example
~
keep[T: atomic + drop]: fun(value: T)
{
}

main: fun
{
}
```

```errors
Cannot combine 'atomic' and 'drop'
Cannot combine 'atomic' and 'drop'
```

## An atomic counter type

Atomic types are records that hold the value and do every access to it through `atomic`. Like any method that changes its record, a method that writes the value takes `mut self`. Threads share one counter through a pointer to it, and each thread calls the methods through that pointer:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Atomic[T: atomic]: rec
{
	value: pvt T

	new: op(value: T)
	{
		self.value = value
	}

	load: fun(self) -> T => atomic acquire self.value

	store: fun(mut self, value: T)
	{
		atomic release self.value = value
	}

	swap: fun(mut self, value: T) -> T => atomic self.value = value

	add: fun(mut self, amount: T) -> T => atomic self.value += amount

	compareSwap: fun(mut self, expected: T, desired: T) -> bool => atomic self.value == expected = desired
}

main: fun
{
	var hits = Atomic[u64](0)
	val shared = @hits
	shared.store(3)
	shared.add(4)
	printf("%llu\n", hits.load())

	var busy = Atomic[bool](false)
	printf("%d %d\n", i32(busy.compareSwap(false, true)), i32(busy.compareSwap(false, true)))
	printf("%d %d\n", i32(busy.swap(false)), i32(busy.load()))
}
```

```output
7
1 0
1 0
```

`shared` is a `ptr[Atomic[u64]]`, the kind of pointer each thread would hold. `load` only reads, so it takes a plain `self` and also works on a `val` or through an `imm` pointer.

`Atomic[bool]` is fine as long as nothing calls its `add`, since updates are checked where they're used. Adding `busy.add(true)` to the program would be "Cannot use '+=' atomically on 'bool'".
