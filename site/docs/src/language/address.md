# `@` and `*`

`@place` is the address of a place, and `*pointer` is the place a pointer points to.

## Forms

```text
@place
@value
*pointer
*pointer = value
pointer.member
pointer[index]
```

## Rules

- `@` takes the address of a variable, a parameter, a field, an array element, or a place behind a pointer, such as `@p.y` or `@*p`. In a method, `@self` is the address of the receiver.
- The address of a place that can be assigned, such as a `var`, a parameter or a field of one, is a `ptr[T]`. Any other address, such as that of a `val`, a module `val` or the receiver of a `self` method, is an `imm[T]`. Writing through an `imm` is "Cannot write through read-only pointers", except with an [`atomic`](atomic.md) store or update.
- Postfix operators bind tighter than `@` and `*`: `@p.y` is the address of the field `y`, `@values[i]` that of an element, and `*p.next` reads through the field `next`. `(*p).x` reads a field of the target.
- The address of a whole array, `@values`, points to the array. It converts to a pointer to the first element where one is expected, as in `val first: ptr[i32] = @values`.
- `@` on a value that isn't stored, such as `@Rect(1, 2)`, a literal or the result of a call, stores it in a variable without a name, as if a `val` on the line before held it. The pointer is an `imm`, and the value lives until the end of the block, when its destructor runs. The body of an `if`, an `else` or a loop counts as a block even without braces. Returning such an address is "Cannot return addresses of locals", as for a local.
- A method, property, indexer or conversion with a `self` receiver takes its value's address the same way, so a temporary it's called on also lives until the end of the block. One with `own self` takes the value over instead.
- `@` on a constant copies the constant into a variable without a name in the same way. A copy of more than 256 bytes gets the `LargeConstantCopy` warning "Copies 400 bytes", or "May copy 400 bytes or more" when the size depends on a type parameter. A module `val` is stored once, and its address copies nothing.
- A property has no address: "Cannot take the address of properties". An indexer always returns a pointer, so `@v[i]` is the element's address.
- `*p` is the place `p` points to: it can be read, assigned, and have its address taken. Reading it copies the value, so a value that can't be copied is moved out only with [`own`](own.md): "Cannot move 'File' values implicitly".
- `*` needs a pointer with a target type: "Cannot dereference untyped pointers", "Cannot dereference type 'integer literal'". A type that declares a `*` operator can be dereferenced too.
- `.` looks through one pointer, like C's `->`, so `p.x` and `p.area()` reach the target's members. A pointer to a pointer needs a `*` first, as in `(*pp).x`: "Type 'ptr[Point]' has no member 'x'".
- Adding an integer to a pointer moves it by that many elements, `p[i]` is `*(p + i)`, and subtracting two pointers counts the elements between them, as [Raw memory](../raw-memory.md#pointer-arithmetic) shows.
- `==` and `!=` compare addresses, not the values they point to.
- Nothing checks that a pointer still points to a value. Reading or writing through a null pointer, or through one to a variable whose block has ended, is undefined.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Rect: own rec
{
	width: i32
	height: i32

	drop: op
	{
		printf("drop %d\n", self.width)
	}
}

area: fun(rect: imm[Rect]) -> i32 => rect.width * rect.height

widen: fun(rect: ptr[Rect], amount: i32)
{
	rect.width += amount
}

main: fun
{
	var score = 10
	val p = @score
	*p += 5
	printf("%d %d\n", score, *p)

	var rect = Rect(2, 3)
	widen(@rect, 2)
	val height = @rect.height
	*height = 10
	printf("%d\n", area(@rect))

	{
		printf("%d\n", area(@Rect(1, 2)))
		printf("end of block\n")
	}

	printf("end of main\n")
}
```

```output
15 15
40
2
end of block
drop 1
end of main
drop 4
```

## See also

- [Addresses and dereferencing](../pointers.md#addresses-and-dereferencing) and [Pointers to temporaries and constants](../pointers.md#pointers-to-temporaries-and-constants) in the guide
- [`ptr` and `imm`](ptr.md), [`own`](own.md), [Assignment](assignment.md), [Calls](calls.md)
- [Raw memory](../raw-memory.md) and [The dereference operator](../operators.md#the-dereference-operator) in the guide
