# `ptr` and `imm`

A pointer holds the address of a value stored somewhere else. `ptr[T]` can read and write that `T`, `imm[T]` can only read it, and plain `ptr` and `imm` point to memory of no particular type.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var count = 10
	val pointer = @count
	*pointer += 5
	printLine("{count} {*pointer}")
}
```

```output
15 15
```

## Syntax

```forms
ptr[Type]
imm[Type]
ptr
imm
null
```

## Representation

Every pointer takes 8 bytes, aligned to 8, on the 64-bit targets Celvi builds for. Pointers work like C's `T *`, `const T *`, `void *`, and `const void *`. A [trait object](dyn.md) takes 16 bytes.

A pointer copies, and the copy holds the same address. A pointer has no destructor.

## Taking and following addresses

`@place` gives a `ptr[T]` for a place that can be assigned and an `imm[T]` for one that cannot. `*p` is the place a pointer points to, and `.` reaches members through one, as in `p.x`. [`@` and `*`](address.md) covers them.

## Read-only pointers

Nothing can be written through an `imm`, [`atomic`](atomic.md) writes included. `imm` covers only the value it points to, not what that value points to. The value can still change through its own name or another pointer.

## null

`null` points nowhere. It is the address 0, it converts to every pointer type, and it is the default: `ptr[i32]()` gives it, and a `var` declared without a value starts with it. Pointers meet `T: null`.

```celvi
~ mod example
~
~ use std.io.printLine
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
	val second = Node(2, null)
	val first = Node(1, @second)
	printLine("{length(@first)} {length(null)}")
}
```

```output
2 0
```

## Conversions

A pointer converts on its own from `ptr[T]` to `imm[T]`, `ptr`, and `imm`, from `imm[T]` to `imm`, and from `ptr` to `imm`. A pointer to an array converts to one to its first element. [`cstr`](str.md) and [trait objects](dyn.md) have conversions of their own.

Every other conversion is written out.

| From | To | Written |
| --- | --- | --- |
| `imm[T]` | `ptr[T]` | `ptr[T](p)` |
| `ptr[T]` | `ptr[U]` | `ptr[U](p)` |
| `ptr` or `imm` | `ptr[T]` or `imm[T]` | `ptr[T](raw)`, `imm[T](raw)` |
| a pointer | an integer | `usize(p)`, `isize(p)` |
| an integer | `ptr[T]` | `ptr[T](address)` |

An untyped pointer cannot be read through, indexed, or used to reach members.

## Arithmetic

Adding an integer to a pointer moves it by that many elements, and so do subtracting one, `+=`, and `-=`. `p[i]` is `*(p + i)`, and `i` can be negative. The integer can be of any type up to 32 bits, `isize`, or `usize`. Other types need a conversion. On an untyped pointer, the steps are bytes.

Subtracting two pointers of the same type gives the number of elements between them, as an `isize`. For a type of size zero it is an error, and in generic code where the type turns out to have size zero, it stops the program.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var values = [10, 20, 30, 40]
	val first: ptr[i32] = @values
	val last = first + 3
	last[-1] += 1
	printLine("{*last} {last[-1]} {last - first}")
}
```

```output
40 31 3
```

## Comparison

`==` and `!=` compare addresses: between pointers to the same type, writable or not, with `null`, and with untyped pointers. `<`, `<=`, `>`, and `>=` order pointers to the same type. Pointers to different types do not compare.

## Safety

Nothing checks that a pointer is still good: that what it points to still exists, that it is not null when read through, or that an index stays in bounds. Two pointers can point to the same value. Using a bad pointer is undefined, as in C.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot write through read-only pointers | Something is written through an `imm`. |
| Cannot convert type 'imm[i32]' to 'ptr[i32]' | A conversion that must be written out is not. |
| Cannot dereference untyped pointers | An untyped pointer is read through. |
| Cannot index into type 'ptr' | An untyped pointer is indexed. |
| Type 'ptr' has no member 'x' | A member is reached through an untyped pointer. |
| No operation defined for '+' between 'ptr[i32]' and 'i64' | The integer added to a pointer is wider than 32 bits and not `isize` or `usize`. |
| Cannot subtract pointers to zero-size type 'Empty' | Two pointers to a type of size zero are subtracted. |
| cannot subtract pointers to zero-size type 'Empty' | The same, in generic code. This panic stops the program. |
| No operation defined for '==' between 'imm[i64]' and 'imm[i32]' | Pointers to different types are compared. |

## See also

- [Pointers](../pointers.md) and [Raw memory](../raw-memory.md) in the guide
- [`@` and `*`](address.md), [`dyn`](dyn.md), [`str` and `cstr`](str.md)
- [Conversions](conversions.md), [Constraints](constraints.md)
