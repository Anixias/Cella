# `own`

`own` moves a value out of a place, or stores a value into a place that holds none. It also marks a method that takes its value, and declares types whose values only move.

```celvi
~ mod example
~
~ use std.io.printLine
~
File: own rec
{
	id: i32

	drop: op
	{
		printLine("close {self.id}")
	}
}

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
	printLine("{first.id} {second.id}")
}
```

```output
2 1
close 1
close 2
```

## Syntax

```forms
own place
own place = value
```

A receiver that takes the value, and types that only move:

```forms
name: fun(own self) -> Type
Name: own rec { fields }
Name: own enum { cases }
```

## Copying and moving

A value of a type that copies is copied wherever it is used by value, and the place stays usable. Numbers, `bool`, `char`, `str`, `cstr`, `fstr`, pointers, functions, and unions are such types. So are records, arrays, and enums whose contents all copy, unless they are declared `own`.

Any other value moves where it is used by value. That is when it is passed to a parameter, stored in a variable, field, element, or payload, assigned, returned, or used as an `own self` receiver. Nothing is written at the move.

Reading a field, taking an address with `@`, and calling a `self` or `mut self` method move nothing.

## Moved values

Using a variable after its value moved is an error, with a note giving the line of the move. Using a record whose field moved out is an error too. A `var` is usable again once it is given a new value.

A value moved on only some paths is destroyed at the end of its scope only when it was not moved. The code after the paths join cannot use it.

## Moving through pointers

A plain use moves out of a place the function owns. That is a local variable, a parameter, or a field or constant-index element of one. A plain use cannot move through a pointer.

`own *p`, `own p.field`, and `own p[i]` move a value out through a pointer. The place is left without a value, and the compiler does not keep track of it.

`own place = value` stores through a pointer without destroying what the place held, for a place that holds no value. It works only through pointers, and cannot combine with an operator.

A read-only pointer cannot move its target. `own` takes a place, not a computed value.

`own` on a place that a plain use would already move or copy from, such as a local variable or a parameter, is allowed and gets a hint.

## Places that cannot be moved out of

A module variable cannot be moved out of. Neither can a captured variable, inside the lambda, or an array element at an index computed at run time.

A field of a value whose type has a destructor cannot be moved out, except by the type's own destructor and its `own self` methods. When an `own self` method moves a field out, the value's destructor does not run.

## Receivers

A `self` receiver is read-only and cannot be moved. A `mut self` method can move a field out of `self`, but must fill it again before it ends.

An `own self` method gets its own value. That is a copy for a type that copies, and otherwise the caller's value, which moves in. The value is destroyed when the method ends, unless the method moves it on.

```celvi
~ mod example
~
~ use std.io.printLine
~
File: own rec
{
	id: i32

	send: fun(own self) -> i32
	{
		printLine("sending {self.id}")
		ret self.id
	}

	drop: op
	{
		printLine("close {self.id}")
	}
}

main: fun
{
	var file = File(1)
	val sent = file.send()
	printLine("sent {sent}")
	file = File(2)
	printLine("end")
}
```

```output
sending 1
close 1
sent 1
end
close 2
```

## Types that only move

`own rec` and `own enum` declare types whose values always move. A record with a destructor, or a record or enum that holds an owning value, must be declared that way, as [`rec`](rec.md) and [`enum`](enum.md) describe. Unions cannot be `own`.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot move 'File' values implicitly | A plain use moves a value out through a pointer. |
| Cannot assign with 'own' except through pointers | `own place = value` stores into a place not reached through a pointer. |
| Cannot use 'own' on compound assignments | `own` is combined with a compound assignment. |
| Cannot move through read-only pointers | A value is moved out through an `imm`. |
| Cannot move unstored values | `own` is used on a computed value. |
| Redundant 'own' | `own` is on a place that a plain use already moves or copies from. This is a hint. |
| Cannot move module variables | A module variable is moved out of. |
| Cannot move captured variables | A captured variable is moved out of inside the lambda. |
| Cannot move array elements at computed indices | An array element at an index computed at run time is moved out of. |
| Cannot move fields out of values with destructors | A field is moved out of a value whose type has a destructor. |
| Cannot move read-only parameters | A `self` receiver is moved out of. |
| Cannot leave 'self' partly moved | A `mut self` method ends with a field of `self` moved out. |
| Cannot use moved values | A variable is used after its value moved. |
| Moved here in an earlier iteration | The note on a use after a move made in an earlier pass of a loop. |
| Cannot use partly moved values | A record is used after a field moved out. |
| Cannot declare 'own' unions | A union is declared `own`. |

## See also

- [Moving values](../ownership.md#moving-values) in the guide
- [Pointers and ownership](../pointers.md#pointers-and-ownership) and [Consuming the value](../methods.md#consuming-the-value) in the guide
- [Values with destructors](../raw-memory.md#values-with-destructors) in the guide
- [`drop`](drop.md), [`rec`](rec.md), [`enum`](enum.md), [`@` and `*`](address.md)
