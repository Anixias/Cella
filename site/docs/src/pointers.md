# Pointers

A pointer holds the address of a value that is stored somewhere else. Pointers are how a function reads or changes a variable that belongs to its caller, how one value refers to another, and how a program reaches memory from an allocator. They work as they do in C: a pointer is a plain address, and the compiler doesn't check that what it points to is still there.

There are two pointer types. `ptr[T]` can read and write its target, and `imm[T]` can only read it. This chapter covers both, and how to pass values to functions with them. [Raw memory](raw-memory.md) covers pointer arithmetic, allocation and storage without a value.

Examples that need a value that can't be copied use the `File` record from [Ownership](ownership.md), with its declaration hidden: one `id` field and a destructor that prints `close` and the id.

## Addresses and dereferencing

`@place` is the address of a place: a variable, a field, an array element, or a value behind another pointer. `*p` is the place `p` points to, which can be read and assigned:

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
	var score = 10
	val p = @score
	*p += 5
	val copy = *p
	*p = 1
	printf("%d %d\n", score, copy)
}
```

```output
1 15
```

`*p` and `score` are the same place, so a change through one is visible through the other. `val copy = *p` reads the value at that moment, and the later change doesn't affect it.

A pointer is plain data. It copies, it can be stored in any variable, field or array, and it has no destructor. Assigning to a pointer variable points it somewhere else, while assigning to `*p` changes the target:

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
	var a = 1
	var b = 2
	var p = @a
	*p = 10
	p = @b
	*p = 20
	printf("%d %d\n", a, b)
}
```

```output
10 20
```

## Read-only pointers

The type of `@place` depends on the place. The address of something writable, like a `var`, is a `ptr[T]`. The address of something that can't be assigned, like a `val`, is an `imm[T]`:

| Type | Points to | In C |
| --- | --- | --- |
| `ptr[T]` | a `T` that can be read and written | `T *` |
| `imm[T]` | a `T` that can only be read | `const T *` |

Writing through an `imm[T]` is an error. A `ptr[T]` converts to an `imm[T]` by itself, but not the other way around:

```celvi error
~ mod example
~
main: fun
{
	var score = 10
	val limit = 50
	val reader: imm[i32] = @score
	*reader = 5
	val writer: ptr[i32] = @limit
}
```

```errors
Cannot write through read-only pointers
Cannot convert type 'imm[i32]' to 'ptr[i32]'
```

`imm` only says that this pointer doesn't write. The target can still change through its own name or through another pointer, and a read-only pointer to it sees the change:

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
	var score = 10
	val reader: imm[i32] = @score
	score = 11
	printf("%d\n", *reader)
}
```

```output
11
```

`imm` also covers only the value it points to, not what that value points to in turn. This is how `const` works in C. Here `team` can't be changed, but the number its field points to can:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Team: rec
{
	score: ptr[i32]
}

win: fun(team: imm[Team])
{
	*team.score += 1
}

main: fun
{
	var score = 2
	val team = Team(@score)
	win(@team)
	printf("%d\n", score)
}
```

```output
3
```

## Pointer parameters

A parameter takes its argument by value ([Functions](functions.md#parameters)). For a type that copies, the function gets its own copy. A type that can't be copied moves into the function, and the caller can't use it afterwards. Often neither is what's needed: the function should look at the caller's value, or change it, and leave it where it is. Then it takes a pointer, and the call passes an address:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 		printf("close %d\n", self.id)
~ 	}
~ }
~
describe: fun(file: imm[File])
{
	printf("file %d\n", file.id)
}

renumber: fun(file: ptr[File], id: i32)
{
	file.id = id
}

main: fun
{
	var file = File(1)
	describe(@file)
	renumber(@file, 5)
	describe(@file)
	printf("end of main\n")
}
```

```output
file 1
file 5
end of main
close 5
```

`main` still owns `file` after the calls, so the file is closed once, at the end of `main`. The parameter's type says what the function may do with it:

| The function | Parameter | Call |
| --- | --- | --- |
| needs its own value, or takes the value over | `file: File` | `f(file)` |
| reads the caller's value | `file: imm[File]` | `f(@file)` |
| changes the caller's value | `file: ptr[File]` | `f(@file)` |

Small values that copy, like numbers, are usually passed by value even when the function only reads them, as in `fun(n: i32)`.

The `@` is never added by the compiler, so a call always shows which arguments the function can reach. Leaving it out is an error, and so is passing the address of something that can't be written to a function that writes:

```celvi error
~ mod example
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 	}
~ }
~
describe: fun(file: imm[File])
{
}

renumber: fun(file: ptr[File], id: i32)
{
	file.id = id
}

main: fun
{
	val file = File(1)
	describe(file)
	renumber(@file, 5)
}
```

```errors
Cannot convert type 'File' to 'imm[File]'
Cannot convert type 'imm[File]' to 'ptr[File]'
```

The pointer must point to exactly the parameter's type, because the function reads and writes the memory as that type. An `i64` can't stand in for an `i32`:

```celvi error
~ mod example
~
damage: fun(health: ptr[i32], amount: i32)
{
	*health -= amount
}

main: fun
{
	var health: i64 = 10
	damage(@health, 3)
}
```

```errors
Cannot convert type 'ptr[i64]' to 'ptr[i32]'
```

### Replacing the caller's value

Assigning to `*p` replaces the whole value it points to. As with any assignment, the old value is destroyed first:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 		printf("close %d\n", self.id)
~ 	}
~ }
~
reopen: fun(file: ptr[File])
{
	*file = File(file.id + 1)
}

main: fun
{
	var file = File(1)
	reopen(@file)
	printf("now %d\n", file.id)
}
```

```output
close 1
now 2
close 2
```

## Members through pointers

`.` looks through one pointer, like C's `->`. Fields, methods and properties of the target are reached directly, and fields can be assigned and have their own address taken:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Point: rec
{
	x: i32
	y: i32

	sum: fun(self) -> i32 => self.x + self.y
}

shift: fun(p: ptr[Point], dx: i32)
{
	p.x += dx
}

double: fun(n: ptr[i32])
{
	*n *= 2
}

main: fun
{
	var point = Point(1, 2)
	val p = @point
	shift(p, 3)
	double(@p.y)
	printf("%d %d %d\n", point.x, point.y, p.sum())
}
```

```output
4 4 8
```

`p` is already a pointer, so `shift(p, 3)` passes it as it is. `@p.y` is the address of the field `y` of the point, not of anything in `p`.

Chains of pointers work the same way, one level per `.`:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Node: rec
{
	value: i32
	next: imm[Node]
}

main: fun
{
	val third = Node(4, null)
	val second = Node(2, @third)
	val head = Node(1, @second)
	printf("%d\n", head.value + head.next.value + head.next.next.value)
}
```

```output
7
```

`.` looks through exactly one pointer. A `ptr[ptr[Point]]` needs a `*` first, as in `(*pp).x`:

```celvi error
~ mod example
~
Point: rec
{
	x: i32
}

main: fun
{
	var point = Point(1)
	val p = @point
	val pp = @p
	val x = pp.x
}
```

```errors
Type 'ptr[Point]' has no member 'x'
```

## Receivers

A method reaches its value without a pointer in its signature. The way `self` is written says what the method does with it:

| Receiver | `self` is | The method can |
| --- | --- | --- |
| `self` | the caller's value | read it |
| `mut self` | the caller's value | read and change it |
| `own self` | the method's own value | take it over: copied if it copies, moved if it doesn't |

A call doesn't write `@`. `x.m()` reaches `x` in the way the method declares:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Account: own rec
{
	id: i32
	balance: i32

	drop: op
	{
		printf("close %d\n", self.id)
	}

	report: fun(self) => printf("account %d has %d\n", self.id, self.balance)

	deposit: fun(mut self, amount: i32)
	{
		self.balance += amount
	}

	finish: fun(own self) -> i32
	{
		printf("finishing %d\n", self.id)
		ret self.balance
	}
}

main: fun
{
	var account = Account(1, 10)
	account.deposit(5)
	account.report()
	val left = account.finish()
	printf("left %d\n", left)
}
```

```output
account 1 has 15
finishing 1
close 1
left 15
```

`account.finish()` moves `account` into the method, and `account` can't be used after it.

`self` is the value itself, not a pointer to it. A method that needs a pointer to its receiver writes `@self`, which is an `imm[Account]` in a `self` method and a `ptr[Account]` in a `mut self` method. The method can't change a plain `self`, and can't move it or its fields away, because the value belongs to the caller. A `mut self` method needs a receiver that can be changed:

```celvi error
~ mod example
~
Counter: rec
{
	count: i32

	reset: fun(self)
	{
		self.count = 0
	}

	bump: fun(mut self)
	{
		self.count += 1
	}
}

make: fun -> Counter => Counter(1)

main: fun
{
	val fixed = Counter(1)
	fixed.bump()
	make().bump()
}
```

```errors
Cannot reassign read-only parameters
Cannot modify values
Cannot modify unstored values
```

[Methods](methods.md) covers methods in full.

## Null

`null` is the pointer that points nowhere. It converts to every pointer type, and a pointer compares with it using `==` and `!=`. A pointer starts as null when its storage is zeroed, as in a `var` declared without a value or a record built with `T()`:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Node: rec
{
	value: i32
	next: imm[Node]
}

length: fun(head: imm[Node]) -> i32
{
	var count = 0
	var node = head
	while node != null
	{
		count += 1
		node = node.next
	}

	ret count
}

main: fun
{
	var last: imm[Node]
	val empty = Node()
	val second = Node(2, last)
	val first = Node(1, @second)
	printf("%d %d %d\n", length(@first), length(@empty), i32(empty.next == null))
}
```

```output
2 1 1
```

Nothing stops a null pointer from being dereferenced. Reading or writing through one is undefined and usually crashes the program, as in C.

## Pointers to temporaries and constants

`@` also works on a value that isn't stored in a variable, such as a literal, a record built inline or the result of a call. The value is stored in a variable without a name, exactly as if a `val` on the line before held it:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Size: rec
{
	width: i32
	height: i32
}

area: fun(size: imm[Size]) -> i32 => size.width * size.height

first: fun(values: imm[array[u8, 3]]) -> i32 => i32((*values)[0])

main: fun
{
	printf("%d\n", area(@Size(3, 4)))
	printf("%d\n", first(@[7, 8, 9]))
}
```

```output
12
7
```

Because it stands for a `val`, the pointer is an `imm`, and the value lives until the end of the block, not the end of the statement. For a type with a destructor, that's when the destructor runs:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 		printf("close %d\n", self.id)
~ 	}
~ }
~
describe: fun(file: imm[File])
{
	printf("file %d\n", file.id)
}

main: fun
{
	describe(@File(1))
	printf("next statement\n")
	{
		describe(@File(2))
	}

	printf("end of main\n")
}
```

```output
file 1
next statement
file 2
close 2
end of main
close 1
```

A value that must be released early, like a file or a lock, goes in a block of its own, as `File(2)` does here. Naming it wouldn't release it any sooner, since a `val` lives just as long.

The block is the one the expression is in. The body of an `if`, an `else` or a loop counts as a block even without braces, so each pass of a loop destroys its own values. A value in the condition of a `while` lives until that pass ends. A value in an arm of a `match` that gives a value belongs to the block around the `match`, so the pointer stays good after it:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 		printf("close %d\n", self.id)
~ 	}
~ }
~
main: fun
{
	for i in 1..3
		printf("loop %d\n", (@File(i)).id)

	val small = false
	val file = match small
	{
		true => @File(10)
		false => @File(20)
	}

	printf("chose %d\n", file.id)
}
```

```output
loop 1
close 1
loop 2
close 2
chose 20
close 20
```

A constant works the same way. `@limit` copies the constant into a variable without a name, just as writing the constant's value there would:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Size: rec
{
	width: i32
	height: i32
}

standard: const Size = Size(640, 480)

area: fun(size: imm[Size]) -> i32 => size.width * size.height

main: fun
{
	printf("%d\n", area(@standard))
}
```

```output
307200
```

Copying a large constant on every call is rarely wanted, so a copy of more than 256 bytes is a warning, "Copies 1024 bytes". In generic code, where the size depends on a type parameter, it reads "May copy 1024 bytes or more". A module variable declared with `val` is stored once, and its address copies nothing, so it suits large tables better. It can't be used where a constant is needed, such as an array's length.

The same holds wherever a pointer to a value without a name is made without writing `@`. A method, property, indexer or [conversion](conversions.md#receivers) with a `self` receiver gets the address of its value, so `open(1).describe()` keeps the file until the end of the block. So do a loop such as `for @x in names()` and a match with `@` bindings on the result of a call. A receiver taken with `own self` is moved instead, and destroyed by the method.

A [property](methods.md#properties) looks like a stored value but isn't, so `@` rejects it:

```celvi error
~ mod example
~
Gauge: rec
{
	level: i32

	percent: prop i32
	{
		get(self) => self.level * 100
		set(mut self, value)
		{
			self.level = value / 100
		}
	}
}

main: fun
{
	var gauge = Gauge(1)
	val p = @gauge.percent
}
```

```errors
Cannot take the address of properties
```

## Pointers and ownership

A pointer doesn't own its target. Nothing happens to the target when the pointer goes away, and a function that gets a pointer isn't responsible for destroying what it points to.

It also can't take the value by accident. A plain use of `*p` moves nothing: copying is fine for a type that copies, and for any other type it's an error.

```celvi error
~ mod example
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 	}
~ }
~
archive: fun(file: File)
{
}

store: fun(file: ptr[File])
{
	archive(*file)
	val kept = *file
}

main: fun
{
}
```

```errors
Cannot move 'File' values implicitly
Cannot move 'File' values implicitly
```

Looking at the value in place needs no move: `file.id` reads a field, and `@file.id` or `file` itself passes a pointer on.

To move a value out from behind a pointer, write `own *p`. That leaves the target without a value, and the compiler doesn't keep track of it. The code must put a new value there with `own *p = value`, which stores without destroying anything first. `swap` is the usual example:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 		printf("close %d\n", self.id)
~ 	}
~ }
~
swap: fun(a: ptr[File], b: ptr[File])
{
	val kept = own *a
	own *a = own *b
	own *b = kept
}

main: fun
{
	var first = File(1)
	var second = File(2)
	swap(@first, @second)
	printf("%d %d\n", first.id, second.id)
}
```

```output
2 1
close 1
close 2
```

Forgetting to fill the place again isn't an error here. The owner still destroys the old value at the end of its scope, after it was already moved somewhere else. [Raw memory](raw-memory.md#values-with-destructors) has the full set of these operations.

Taking the address of a variable after its value was moved, or before it has one, is checked:

```celvi error
~ mod example
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 	}
~ }
~
archive: fun(file: File)
{
}

main: fun
{
	val file = File(1)
	archive(file)
	val p = @file
	var later: File
	val q = @later
}
```

```errors
Cannot use moved values
Cannot use uninitialized values
```

## Storing and returning pointers

A pointer can be kept in a record, an array or a module variable, and returned from a function. This function returns whichever of its arguments points to the larger value:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
larger: fun(a: ptr[i32], b: ptr[i32]) -> ptr[i32]
{
	if *a > *b
		ret a

	ret b
}

main: fun
{
	var red = 3
	var blue = 7
	*larger(@red, @blue) = 0
	printf("%d %d\n", red, blue)
}
```

```output
3 0
```

Returning the address of something that ends with the function is always a mistake, and the compiler rejects it when the returned expression shows it: the address of a local variable, of a parameter taken by value, of a field or element of one, or of a value without a name, and a pointer that a match binds with `@` into one of them. A constructor that keeps such an address in `self` is rejected too:

```celvi error
~ mod example
~
Holder: rec
{
	value: imm[i32]

	new: op
	{
		val n = 1
		self.value = @n
	}
}

local: fun -> imm[i32]
{
	val n = 1
	ret @n
}

parameter: fun(n: i32) -> ptr[i32] => @n

temporary: fun -> imm[i32] => @5

Slot: enum
{
	none
	held(value: i32)
}

bound: fun(slot: Slot) -> imm[i32] => match slot { held(@value) => value, else => null }

~ main: fun
~ {
~ }
```

```errors
Cannot keep addresses of locals
Cannot return addresses of locals
Cannot return addresses of locals
Cannot return addresses of locals
Cannot return addresses of locals
```

This check only looks at the returned expression itself. An address that takes a detour, through a variable or another function, isn't noticed ([What isn't checked](#what-isnt-checked)).

## Pointers in loops and patterns

A loop and a pattern can bind a pointer to an element or a payload instead of its value. `for @x in values` points `x` at each element in turn, which is how a loop changes elements, or looks at elements that can't be copied:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 		printf("close %d\n", self.id)
~ 	}
~ }
~
main: fun
{
	var scores = [1, 2, 3]
	for @score in scores
		*score *= 10

	printf("%d %d %d\n", scores[0], scores[1], scores[2])
	val files = [File(1), File(2)]
	for @file in files
		printf("file %d\n", file.id)
}
```

```output
10 20 30
file 1
file 2
close 2
close 1
```

`full(@file)` does the same for the payload of an enum case:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 		printf("close %d\n", self.id)
~ 	}
~ }
~
Slot: own enum
{
	empty
	full(file: File)
}

main: fun
{
	var slot = Slot.full(File(1))
	if slot is full(@file)
		file.id += 10

	if slot is full(@file)
		printf("holds %d\n", file.id)
}
```

```output
holds 11
close 11
```

As with `@` on a variable, the pointers are `ptr` when the array or enum can be written, and `imm` otherwise. [Arrays](arrays.md) and [Pattern matching](pattern-matching.md) cover these forms.

## Pointers in function types

A function type lists its parameters' types, and pointers are types like any other: `fun[ptr[i32], i32]` takes a pointer to an `i32` and an `i32`. A function value is called like the function:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
damage: fun(health: ptr[i32], amount: i32)
{
	*health -= amount
}

apply: fun(action: fun[ptr[i32], i32], target: ptr[i32])
{
	action(target, 4)
}

main: fun
{
	var health = 20
	val hurt = damage
	hurt(@health, 3)
	apply(damage, @health)
	printf("%d\n", health)
}
```

```output
13
```

The parameter types must match exactly. A function that takes an `imm[i32]` isn't a `fun[ptr[i32]]`, even though a `ptr[i32]` converts to an `imm[i32]` in a call:

```celvi error
~ mod example
~
look: fun(n: imm[i32])
{
}

main: fun
{
	val action: fun[ptr[i32]] = look
}
```

```errors
Cannot convert type 'fun[imm[i32]]' to 'fun[ptr[i32]]'
```

[Function values and closures](closures.md) covers function types in full.

## Comparing pointers

`==` and `!=` compare two addresses, not the values they point to. To compare the values, dereference both sides:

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
	val a = 5
	val b = 5
	val p = @a
	val q = @b
	printf("%d %d %d\n", i32(p == q), i32(*p == *q), i32(p == @a))
}
```

```output
0 1 1
```

A `ptr[T]` and an `imm[T]` compare with each other, and any pointer compares with `null` and with the [untyped pointer](raw-memory.md#the-untyped-pointer). Pointers of one type also have an order by address, with `<`, `<=`, `>` and `>=`, which is useful within one array or allocation. Pointers to different types don't compare:

```celvi error
~ mod example
~
main: fun
{
	val wide: i64 = 1
	val small: i32 = 1
	val same = @wide == @small
}
```

```errors
No operation defined for '==' between 'imm[i64]' and 'imm[i32]'
```

## Evaluation order

Arguments are evaluated from left to right, and an argument passed by value is read when its turn comes. An `@` argument runs its own expressions in that order, such as the index in `@values[pick()]`, but the place itself is reached only when the call starts, after all the other arguments:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
pick: fun -> usize
{
	printf("pick\n")
	ret 1
}

reset: fun(values: ptr[array[i32, 3]]) -> i32
{
	printf("reset\n")
	*values = [7, 8, 9]
	ret 5
}

show: fun(value: i32, extra: i32)
{
	printf("value %d\n", value)
}

add: fun(slot: ptr[i32], amount: i32)
{
	*slot += amount
}

main: fun
{
	var values = [1, 2, 3]
	show(values[pick()], reset(@values))
	values = [1, 2, 3]
	add(@values[pick()], reset(@values))
	printf("%d %d %d\n", values[0], values[1], values[2])
}
```

```output
pick
reset
value 2
pick
reset
7 13 9
```

`show` gets the `2` that was read before `reset` ran. `add` gets the address of the element, so it changes the new array.

A value can't be moved and pointed to in the same call, since the pointer would be left pointing at nothing:

```celvi error
~ mod example
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 	}
~ }
~
merge: fun(first: imm[File], second: File)
{
}

main: fun
{
	val file = File(1)
	merge(@file, file)
}
```

```errors
Cannot use moved values
```

## What isn't checked

Apart from the checks in this chapter, the compiler doesn't follow pointers. This program compiles, and `p` points at a variable that no longer exists:

```celvi norun
~ mod example
~
pass: fun(p: imm[i32]) -> imm[i32] => p

dangle: fun -> imm[i32]
{
	val local = 5
	ret pass(@local)
}

main: fun
{
	val p = dangle()
	pass(p)
}
```

None of these are errors, and using the pointer afterwards is undefined, as in C:

- keeping a pointer to a variable after the variable's block ends, or after its value was moved or replaced;
- keeping a pointer into something that moves its contents, such as an element of a list that grows;
- dereferencing a null pointer;
- turning an `imm[T]` into a `ptr[T]` with a conversion ([Raw memory](raw-memory.md#converting-pointers)) and writing through it to something in read-only memory, such as a string literal.

The compiler doesn't check how pointers overlap either. The same variable can be passed to several parameters of one call, and a change made through one pointer is visible through the others at once, while a copy keeps the value from the time of the call:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
watch: fun(target: ptr[i32], seen: imm[i32], copied: i32)
{
	*target = 100
	printf("%d %d %d\n", *target, *seen, copied)
}

main: fun
{
	var n = 1
	watch(@n, @n, n)
}
```

```output
100 100 1
```

A function that takes two pointers can't assume they point to different values.
