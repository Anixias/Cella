# `@` and `*`

`@place` is the address of a place, and `*pointer` is the place a pointer points to.

```celvi
~ mod example
~
~ use std.io.printLine
~
Rect: rec { width: i32, height: i32 }

widen: fun(rect: ptr[Rect], amount: i32)
{
	rect.width += amount
}

main: fun
{
	var rect = Rect(2, 3)
	widen(@rect, 2)
	val height = @rect.height
	*height = 10
	printLine("{rect.width} {rect.height}")
}
```

```output
4 10
```

## Syntax

```forms
@place
@value
*pointer
*pointer = value
pointer.member
pointer[index]
```

## Taking addresses

`@` takes the address of a variable, a parameter, a field, an array element, or a place behind a pointer, such as `@p.y` or `@*p`. In a method, `@self` is the address of the receiver.

The address of a place that can be assigned, such as a `var`, a parameter, or a field of one, is a `ptr[T]`. Any other address is an `imm[T]`, such as that of a `val`, a module `val`, or the receiver of a `self` method. Nothing can be written through an `imm`, [`atomic`](atomic.md) writes included.

The address of a whole array, `@values`, points to the array. It converts to a pointer to the first element where one is expected, as in `val first: ptr[i32] = @values`.

A property has no address. An indexer always returns a pointer, so `@v[i]` is the element's address.

## Precedence

Postfix operators bind tighter than `@` and `*`. `@p.y` is the address of the field `y`, `@values[i]` is that of an element, and `*p.next` reads through the field `next`. `(*p).x` reads a field of the target.

## Temporaries and constants

`@` on a value that is not stored, such as `@Rect(1, 2)`, a literal, or the result of a call, stores it in a variable without a name. It works as if a `val` on the line before held the value. The pointer is an `imm`, and the value lives until the end of the block, when its destructor runs. The body of an `if`, an `else`, or a loop counts as a block even without braces. Returning such an address is an error, as for a local.

A method, property, indexer, or conversion with a `self` receiver takes its value's address the same way, so a temporary it is called on also lives until the end of the block. One with `own self` takes the value over instead.

```celvi
~ mod example
~
~ use std.io.printLine
~
Rect: own rec
{
	width: i32
	height: i32

	drop: op
	{
		printLine("drop {self.width}")
	}
}

area: fun(rect: imm[Rect]) -> i32 => rect.width * rect.height

main: fun
{
	{
		val size = area(@Rect(1, 2))
		printLine("{size}")
		printLine("end of block")
	}

	printLine("end of main")
}
```

```output
2
end of block
drop 1
end of main
```

`@` on a constant copies the constant into a variable without a name in the same way. A copy of more than 256 bytes gets a warning. A module `val` is stored once, and its address copies nothing.

## Dereferencing

`*p` is the place `p` points to. It can be read, assigned, and have its address taken. Reading it copies the value, so a value that cannot be copied is moved out only with [`own`](own.md).

`*` needs a pointer with a target type. A type that declares a `*` operator can be dereferenced too.

`.` looks through one pointer, like C's `->`, so `p.x` and `p.area()` reach the target's members. A pointer to a pointer needs a `*` first, as in `(*pp).x`.

## Arithmetic and comparison

Adding an integer to a pointer moves it by that many elements, and `p[i]` is `*(p + i)`. Subtracting two pointers counts the elements between them, as [Raw memory](../raw-memory.md#pointer-arithmetic) shows.

`==` and `!=` compare addresses, not the values they point to.

## Safety

Nothing checks that a pointer still points to a value. Reading or writing through a null pointer, or through one to a variable whose block has ended, is undefined.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot write through read-only pointers | Something is written through an `imm`. |
| Cannot return addresses of locals | A function returns the address of a temporary or a local. |
| Copies 400 bytes | `@` on a constant copies more than 256 bytes. This is a warning. |
| May copy 400 bytes or more | The same, when the size depends on a type parameter. |
| Cannot take the address of properties | `@` is used on a property. |
| Cannot move 'File' values implicitly | A value that cannot be copied is read through a pointer without `own`. |
| Cannot dereference untyped pointers | An untyped pointer is dereferenced. |
| Cannot dereference type 'integer literal' | Something that is not a pointer is dereferenced. |
| Type 'ptr[Point]' has no member 'x' | A member is reached through a pointer to a pointer. |

## See also

- [Addresses and dereferencing](../pointers.md#addresses-and-dereferencing) and [Pointers to temporaries and constants](../pointers.md#pointers-to-temporaries-and-constants) in the guide
- [`ptr` and `imm`](ptr.md), [`own`](own.md), [Assignment](assignment.md), [Calls](calls.md)
- [Raw memory](../raw-memory.md) and [The dereference operator](../operators.md#the-dereference-operator) in the guide
