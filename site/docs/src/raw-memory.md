# Raw memory

[Pointers](pointers.md) covered pointers to variables. This chapter covers the rest of what C does with pointers: moving through memory with arithmetic, changing what type a pointer points to, getting memory from an allocator, and working with storage that holds no value yet. None of it is checked, so this is code for the inside of a container or an allocator, or for talking to C, rather than for everyday functions.

## The untyped pointer

`ptr` without a type argument is an untyped pointer, like C's `void *`, and `imm` without one is its read-only version, like `const void *`. Every `ptr[T]` converts to `ptr` or `imm` implicitly, and every `imm[T]` to `imm`. `ptr[T](raw)` converts back. An untyped pointer has no target type, so it can't be dereferenced, indexed or used with `.`:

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
	val raw: ptr = @point
	val value = *raw
	val x = raw.x
	val first = raw[0]
}
```

```errors
Cannot dereference untyped pointers
Type 'ptr' has no member 'x'
Cannot index into type 'ptr'
```

## Pointer arithmetic

Adding an integer to a pointer moves it by that many elements, as in C, and subtracting one moves it back. `p[i]` is `*(p + i)`, and the index can be negative:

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
	var values = [10, 20, 30, 40]
	var p = @values[0]
	p[1] = 25
	val third = p + 2
	printf("%d %d %d %d\n", *third, third[-1], p[3], *(1 + p))
	p += 3
	p -= 1
	printf("%d\n", *p)
}
```

```output
30 25 40 25
30
```

The address of a whole array, `@values`, is a pointer to the array. It converts to a pointer to the first element where one is expected, as in `val p: ptr[i32] = @values`.

The offset can be any integer type that converts to `isize` or `usize` without loss on every target: the integer types up to 32 bits, `isize` and `usize`. An `i64` or `u64` offset needs a conversion, as in `p + isize(n)`.

Subtracting two pointers of the same type gives the number of elements between them, as an `isize`:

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
	val values = [10, 20, 30, 40]
	val first = @values[0]
	val last = @values[3]
	val count = last - first
	printf("%lld %d %d\n", count, i32(first < last), i32(last == first + 3))
}
```

```output
3 1 1
```

Arithmetic on an untyped pointer counts bytes. A difference between pointers to a type of size zero has no answer, so it's an error where the size is known and a panic in generic code where it turns out to be zero:

```celvi error
~ mod example
~
Empty: rec

main: fun
{
	var marks: array[Empty, 3]
	val gap = @marks[2] - @marks[0]
}
```

```errors
Cannot subtract pointers to zero-size type 'Empty'
```

## Converting pointers

A pointer becomes less specific on its own: writable to read-only, typed to untyped. Every other conversion is written out:

| From | To | Written |
| --- | --- | --- |
| `ptr[T]` | `imm[T]` | implicit |
| `ptr[T]` | `ptr` or `imm` | implicit |
| `imm[T]` | `imm` | implicit |
| `ptr` | `imm` | implicit |
| `ptr` | `ptr[T]` | `ptr[T](raw)` |
| `imm` | `imm[T]` | `imm[T](raw)` |
| `ptr[T]` | `ptr[U]` | `ptr[U](p)` |
| `imm[T]` | `ptr[T]` | `ptr[T](p)` |
| `ptr[T]` or `imm[T]` | `usize` or `isize` | `usize(p)` |
| `usize` or `isize` | `ptr[T]` or `imm[T]` | `ptr[T](address)` |
| `cstr` | `imm[u8]` | implicit |
| `cstr` | `ptr` or `ptr[u8]` | `ptr[u8](text)` |
| `imm[u8]` | `cstr` | `cstr(bytes)` |

A converted pointer holds the same address, and reading through it reads the memory there as its new type.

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
	var value: u32 = 0x07070707
	val p = @value
	val bytes = ptr[u8](p)
	val address = usize(p)
	val again = ptr[u32](address)
	printf("%d %d\n", i32(bytes[0]), i32(*again == value))
	val text: cstr = "hello"
	val letters = imm[u8](text)
	printf("%c\n", i32(letters[1]))
}
```

```output
7 1
e
```

A typed pointer never becomes a pointer to a different type on its own:

```celvi error
~ mod example
~
main: fun
{
	var value: u32 = 1
	val bytes: ptr[u8] = @value
}
```

```errors
Cannot convert type 'ptr[u32]' to 'ptr[u8]'
```

Turning an `imm[T]` into a `ptr[T]` drops the promise not to write. The storage of a `val` is ordinary memory, so writing through such a pointer changes it, while string literals and constants are in memory that can't be written, and the program crashes.

## Allocating memory

The language has no allocator of its own. Programs call C's `malloc` and `free`, declared in an `ext` block (see [Calling C](calling-c.md)), and size the request with `sizeOf`. `defer` runs a statement when the block ends, however it ends, which keeps the `free` next to its `malloc`:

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
	malloc: fun(size: usize) -> ptr
	free: fun(memory: ptr)
}

main: fun
{
	val count: usize = 5
	val squares = ptr[i32](malloc(count * sizeOf(i32)))
	defer free(squares)
	for i in 0..count
		squares[i] = i32(i * i)

	var total = 0
	for i in 0..count
		total += squares[i]

	printf("%d\n", total)
}
```

```output
30
```

`squares` converts to `ptr` implicitly when it's passed to `free`. Memory that should live as long as a value belongs in a record that frees it in its [destructor](ownership.md#destructors) instead.

## Values with destructors

Assigning through a pointer is an assignment like any other: `*p = v` destroys the value that was there before storing the new one. Memory fresh from `malloc` holds no value yet, so that would run a destructor on garbage. Four forms handle values with destructors in raw memory:

- `own *p = v` stores `v` without destroying anything first.
- `own *p` moves the value out, leaving the memory without one.
- `drop *p` runs the value's destructor in place.
- `*p = v` destroys the old value, then stores `v`.

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ ext
~ {
~ 	malloc: fun(size: usize) -> ptr
~ 	free: fun(memory: ptr)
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
	val p = ptr[File](malloc(sizeOf(File)))
	defer free(p)
	own *p = File(1)
	*p = File(2)
	val taken = own *p
	printf("took %d\n", taken.id)
	own *p = File(3)
	drop *p
	printf("end\n")
}
```

```output
close 1
took 2
close 3
end
close 2
```

The compiler doesn't track what the memory holds. After `own *p` or `drop *p`, reading `*p` again, or forgetting to destroy what's there before `free`, isn't an error.

The same forms work on fields and elements reached through a pointer, as in `own h.file = File(4)` and `own items[0] = File(5)`. They need a pointer that can write, and `own` assignment works only through pointers and never on compound assignments. Moving a value out always needs the `own`:

```celvi error
~ mod example
~
~ ext
~ {
~ 	malloc: fun(size: usize) -> ptr
~ 	free: fun(memory: ptr)
~ }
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
take: fun(file: File)
{
}

main: fun
{
	val p = ptr[File](malloc(sizeOf(File)))
	own *p = File(1)
	take(*p)
	val reader: imm[File] = p
	drop *reader
	var b = File(2)
	own b = File(3)
	val q = ptr[i32](malloc(4))
	own *q += 1
}
```

```errors
Cannot move 'File' values implicitly
Cannot move through read-only pointers
Cannot assign with 'own' except through pointers
Cannot use 'own' on compound assignments
```

A generic function can do the same with a `ptr[T]` for any `T`, as in `drop *memory` on a `memory: ptr[T]` parameter. `drop *p` on a pointer to a trait object is covered in [Trait objects](trait-objects.md).

## Filling `undef` storage

A variable declared `= undef` has storage but no value (see [Variables and constants](variables.md)). Taking the address of a `var` like that with `@` doesn't count as reading it. Once its address has been taken, the compiler treats the storage as filled, so C functions that write their result through a pointer, like `memset`, and loops through a pointer can fill it:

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

fill: fun(target: ptr[i32])
{
	*target = 42
}

main: fun
{
	var cleared: array[i32, 4] = undef
	memset(@cleared, 0, sizeOf(array[i32, 4]))
	var counted: array[i32, 4] = undef
	val first = @counted[0]
	for i in 0..4
		first[i] = i32(i) * 3

	var answer: i32 = undef
	fill(@answer)
	printf("%d %d %d\n", cleared[3], counted[2], answer)
}
```

```output
0 6 42
```

The address of an element covers the whole array, and the address of a field covers only that field. Elements with destructors are stored with `own`, as in `own first[i] = File(i32(i))`. Anything that reads the storage before it's filled is still an error, and so is filling it on only some paths:

```celvi error
~ mod example
~
fill: fun(target: ptr[i32])
{
	*target = 42
}

Pair: rec
{
	left: i32
	right: i32
}

early: fun -> i32
{
	var n: i32 = undef
	n += 1
	ret n
}

sometimes: fun(flag: bool) -> i32
{
	var x: i32 = undef
	if flag
		fill(@x)

	ret x
}

field: fun -> i32
{
	var pair: Pair = undef
	fill(@pair.left)
	ret pair.right
}
~
~ main: fun
~ {
~ }
```

```errors
Cannot use uninitialized values
Cannot use uninitialized values
Cannot use uninitialized values
```

## `sizeOf` and `alignOf`

`sizeOf(X)` is the size of a type or of an expression's type in bytes, and `alignOf(X)` its alignment. Both are compile-time constants of type `usize`, so they can size arrays and module constants, and they print with `%zu`:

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
}

alignUp: fun(offset: usize, alignment: usize) -> usize => (offset + alignment - 1) / alignment * alignment

place[T]: fun(offset: usize) -> usize => alignUp(offset, alignOf(T))

main: fun
{
	val value: u16 = 7
	printf("%zu %zu %zu %zu\n", sizeOf(Mixed), alignOf(Mixed), sizeOf(value), alignOf(array[u16, 5]))
	printf("%zu %zu %zu\n", place[u8](3), place[i32](3), place[f64](3))
}
```

```output
16 8 2 2
3 4 8
```

`place` rounds an offset up to the alignment of `T`, which is what an allocator other than `malloc`, such as an arena, needs before handing out memory for a `T`. Since they're `usize`, storing them in a narrower type needs a conversion, as in `i32(sizeOf(Mixed))`. How records are laid out is covered in [Records](records.md).

## Structures that point into themselves

A value can hold a pointer to its own storage, or to another value that points back. Circular lists are built this way. In this one, an empty list is a single link whose pointers both lead back to itself:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Link: rec
{
	next: ptr[Link]
	prev: ptr[Link]
}

initialize: fun(head: ptr[Link])
{
	head.next = head
	head.prev = head
}

append: fun(head: ptr[Link], link: ptr[Link])
{
	link.next = head
	link.prev = head.prev
	head.prev.next = link
	head.prev = link
}

length: fun(head: ptr[Link]) -> i32
{
	var total = 0
	var link = head.next
	while link != head
	{
		total += 1
		link = link.next
	}

	ret total
}

main: fun
{
	var head = Link()
	initialize(@head)
	var first = Link()
	var second = Link()
	append(@head, @first)
	append(@head, @second)
	printf("%d\n", length(@head))
}
```

```output
2
```

The list stays correct only while `head`, `first` and `second` stay where they are. Copying or moving any of them would leave the others pointing at the old place, and the compiler wouldn't notice.

## What isn't checked

On top of [what isn't checked about pointers](pointers.md#what-isnt-checked), nothing stops any of these, and all of them are undefined at run time, as in C:

- reading or writing past the end of an allocation, through `*` or `[]`;
- freeing memory twice, or using it after `free`;
- reading memory that was never filled, through a pointer;
- reading memory as a type it doesn't hold, through a converted pointer.
