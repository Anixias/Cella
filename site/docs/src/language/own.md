# `own`

`own` moves a value out of a place, stores a value into a place that holds none, marks a method that takes its value, and declares types whose values only move.

## Forms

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

## Rules

- A value of a type that copies is copied wherever it's used by value, and the place stays usable. Numbers, `bool`, `char`, `str`, `cstr`, `fstr`, pointers, functions, unions, and records, arrays and enums whose contents all copy are such types, unless they're declared `own`.
- Any other value moves where it's used by value: passed to a parameter, stored in a variable, field, element or payload, assigned, returned, or used as an `own self` receiver. Nothing is written at the move. Reading a field, taking an address with `@` and calling a `self` or `mut self` method move nothing.
- A plain use moves out of a place the function owns: a local variable, a parameter, or a field or constant-index element of one. Through a pointer, it's an error: "Cannot move 'File' values implicitly".
- `own *p`, `own p.field` and `own p[i]` move a value out through a pointer. The place is left without a value, and the compiler doesn't keep track of it.
- `own place = value` stores through a pointer without destroying what the place held, for a place that holds no value. Anywhere else: "Cannot assign with 'own' except through pointers". It can't combine with an operator: "Cannot use 'own' on compound assignments".
- A read-only pointer can't move its target: "Cannot move through read-only pointers".
- `own` takes a place, not a computed value: "Cannot move unstored values".
- `own` on a place a plain use would already move or copy from, such as a local variable or a parameter, is allowed and gets the hint "Redundant 'own'".
- Some places can't be moved out of:
  - a module variable: "Cannot move module variables";
  - a captured variable, inside the lambda: "Cannot move captured variables";
  - an array element at an index computed at run time: "Cannot move array elements at computed indices";
  - a field of a value whose type has a destructor: "Cannot move fields out of values with destructors". The type's own destructor and its `own self` methods can; in an `own self` method, the value's destructor then doesn't run.
- A `self` receiver is read-only: "Cannot move read-only parameters". A `mut self` method can move a field out of `self`, but must fill it again before it ends: "Cannot leave 'self' partly moved".
- An `own self` method gets its own value: a copy for a type that copies, and otherwise the caller's value, which moves in. The value is destroyed when the method ends, unless the method moves it on.
- Using a variable after its value moved is "Cannot use moved values", with a note giving the line of the move, or "Moved here in an earlier iteration" in a loop. Using a record whose field moved out is "Cannot use partly moved values". A `var` is usable again once it's given a new value.
- A value moved on only some paths is destroyed at the end of its scope only when it wasn't moved, and the code after the paths join can't use it.
- `own rec` and `own enum` declare types whose values always move. A record with a destructor, or a record or enum that holds an owning value, must be declared that way; see [`rec`](rec.md) and [`enum`](enum.md). Unions can't be: "Cannot declare 'own' unions".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
File: own rec
{
	id: i32

	send: fun(own self) -> i32
	{
		printf("sending %d\n", self.id)
		ret self.id
	}

	drop: op
	{
		printf("close %d\n", self.id)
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
	printf("%d %d\n", first.id, second.id)
	val sent = first.send()
	printf("sent %d\n", sent)
	first = File(3)
	printf("end\n")
}
```

```output
2 1
sending 2
close 2
sent 2
end
close 1
close 3
```

## See also

- [Moving values](../ownership.md#moving-values) in the guide
- [Pointers and ownership](../pointers.md#pointers-and-ownership) and [Consuming the value](../methods.md#consuming-the-value) in the guide
- [Values with destructors](../raw-memory.md#values-with-destructors) in the guide
- [`drop`](drop.md), [`rec`](rec.md), [`enum`](enum.md), [`@` and `*`](address.md)
