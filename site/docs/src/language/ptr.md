# `ptr` and `imm`

A pointer holds the address of a value stored somewhere else: `ptr[T]` can read and write that `T`, `imm[T]` can only read it, and plain `ptr` and `imm` point to memory of no particular type.

## Forms

```text
ptr[Type]
imm[Type]
ptr
imm
null
```

## Rules

- Every pointer takes 8 bytes, aligned to 8, on the 64-bit targets Celvi builds for. A pointer to a [trait object](dyn.md) takes 16. They work like C's `T *`, `const T *`, `void *` and `const void *`.
- `@place` gives a `ptr[T]` for a place that can be assigned and an `imm[T]` for one that can't, `*p` is the place a pointer points to, and `.` reaches members through one, as in `p.x`. [`@` and `*`](address.md) covers them.
- Writing through an `imm` is an error, except with an [`atomic`](atomic.md) store or update: "Cannot write through read-only pointers". `imm` covers only the value it points to, not what that value points to, and the value can still change through its own name or another pointer.
- `null` points nowhere: it's the address 0. It converts to every pointer type, and it's the default: `ptr[i32]()` gives it, and a `var` declared without a value starts with it. Pointers meet `T: null`.
- Pointers can be copied; a copy holds the same address. A pointer has no destructor.
- A pointer converts on its own from `ptr[T]` to `imm[T]`, `ptr` and `imm`, from `imm[T]` to `imm`, and from `ptr` to `imm`. A pointer to an array converts to one to its first element, and [`cstr`](str.md) and pointers to a [`dyn`](dyn.md) have conversions of their own. Other conversions are written out: `ptr[T](p)` from `imm[T]`, `ptr[U](p)` from `ptr[T]`, `ptr[T](raw)` and `imm[T](raw)` from untyped pointers, `usize(p)` and `isize(p)` to integers, and `ptr[T](address)` back. Unwritten, it's an error: "Cannot convert type 'imm[i32]' to 'ptr[i32]'".
- An untyped pointer can't be read through: "Cannot dereference untyped pointers", "Cannot index into type 'ptr'", "Type 'ptr' has no member 'x'".
- Adding an integer to a pointer moves it by that many elements, and so do subtracting one, `+=` and `-=`. `p[i]` is `*(p + i)`, and `i` can be negative. The integer can be of any type up to 32 bits, `isize` or `usize`; others need a conversion: "No operation defined for '+' between 'ptr[i32]' and 'i64'". On an untyped pointer, the steps are bytes.
- Subtracting two pointers of the same type gives the number of elements between them, as an `isize`. For a type of size zero it's an error, "Cannot subtract pointers to zero-size type 'Empty'", and in generic code where the type turns out to have size zero, it stops the program with "cannot subtract pointers to zero-size type 'Empty'".
- `==` and `!=` compare addresses, between pointers to the same type, writable or not, with `null`, and with untyped pointers. `<`, `<=`, `>` and `>=` order pointers to the same type. Pointers to different types don't compare: "No operation defined for '==' between 'imm[i64]' and 'imm[i32]'".
- Nothing checks that a pointer is still good: that what it points to still exists, that it isn't null when read through, or that an index stays in bounds. Two pointers can point to the same value. Using a bad pointer is undefined, as in C.

## Example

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

addAll: fun(values: ptr[i32], count: usize, amount: i32)
{
	for i in 0..count
		values[i] += amount
}

main: fun
{
	var values = [10, 20, 30, 40]
	val first: ptr[i32] = @values
	addAll(first, values.length, 1)
	val last = first + 3
	printf("%d %d %lld %d\n", *last, last[-1], last - first, values[0])

	val third = Node(3, null)
	val second = Node(2, @third)
	val head = Node(1, @second)
	printf("%d %d\n", length(@head), length(null))

	val raw: ptr = first
	val bytes = ptr[u8](raw)
	printf("%zu %d\n", sizeOf(raw), bytes + 4 == ptr[u8](first + 1))
}
```

```output
41 31 3 11
3 0
8 1
```

## See also

- [Pointers](../pointers.md) and [Raw memory](../raw-memory.md) in the guide
- [`@` and `*`](address.md), [`dyn`](dyn.md), [`str` and `cstr`](str.md)
- [Conversions](conversions.md), [Constraints](constraints.md)
