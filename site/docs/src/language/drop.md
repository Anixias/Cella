# `drop`

`drop: op` declares a destructor, code that runs when a value of its type is destroyed. `drop *p` destroys the value a pointer points to.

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

main: fun
{
	val first = File(1)
	val second = File(2)
	printLine("end")
}
```

```output
end
close 2
close 1
```

## Syntax

```forms
Name: own rec
{
	fields

	drop: op
	{
		body
	}
}

drop *pointer
```

## Declaring a destructor

Only records declare destructors, in their own body, and the record must be an `own rec`. Enums, unions, traits, and `impl` blocks cannot declare them. A record has at most one.

A destructor has a block body or an `=>` expression body. It takes no parameters and returns nothing.

## Inside a destructor

Inside a destructor, `self` is the value being destroyed. The destructor can read and change the fields of `self`, call methods, and pass `@self` on. It cannot replace `self` or move it.

It can move fields out, and those are skipped when the fields are destroyed afterward.

## When values are destroyed

No code calls a destructor by name. A variable's value is destroyed when its scope ends, however it ends, including through `ret`, `break`, or `cont`. Values in one scope are destroyed in the reverse of the order they were declared.

A temporary is destroyed at the end of its statement, in the reverse of the order temporaries were made. A call result that is not used is destroyed right away. Assignment destroys the old value after the right side is computed. Module variables are destroyed after `main` returns, in reverse order.

A value that was moved is destroyed by its new owner. When it was moved on only some paths, the program checks at run time which owner destroys it.

```celvi
~ mod example
~
~ use std.io.printLine
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 		printLine("close {self.id}")
~ 	}
~ }
~
open: fun(id: i32) -> File => File(id)

main: fun
{
	{
		val inner = File(1)
	}

	var current = File(2)
	current = File(3)
	open(4)
	printLine("{File(5).id} {File(6).id}")
	printLine("end")
}
```

```output
close 1
close 2
close 4
5 6
close 6
close 5
end
close 3
```

## Fields, elements, and payloads

Destroying a record runs its destructor first, then destroys its fields in the reverse of their declared order. An array destroys its elements from last to first, and an enum destroys the payload of the case it holds. A record without a `drop: op` still destroys the fields that own something.

A field cannot be moved out of a value whose type has a destructor, except in that destructor and in the type's `own self` methods. When an `own self` method moves a field out, the value's destructor does not run, and its other fields are destroyed.

```celvi
~ mod example
~
~ use std.io.printLine
~
~ File: own rec
~ {
~ 	id: i32
~
~ 	drop: op
~ 	{
~ 		printLine("close {self.id}")
~ 	}
~ }
~
Log: own rec
{
	primary: File
	backup: File

	drop: op
	{
		printLine("log {self.primary.id} and {self.backup.id}")
	}
}

main: fun
{
	val log = Log(File(1), File(2))
	val files = [File(3), File(4)]
}
```

```output
close 4
close 3
log 1 and 2
close 2
close 1
```

## Destroying early

`drop` cannot be used on a variable. A variable's value is destroyed early by putting it in a block of its own, by assigning it a new value, or by moving it away.

`drop *p` runs the destructor of the value `p` points to, in place. It needs a pointer that can write. Nothing tracks that the memory then holds no value.

```celvi
~ mod example
~
~ use std.io.printLine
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
~ 		printLine("close {self.id}")
~ 	}
~ }
~
main: fun
{
	val p = ptr[File](malloc(sizeOf(File)))
	own *p = File(1)
	drop *p
	free(p)
	printLine("freed")
}
```

```output
close 1
freed
```

## Types with destructors

A type with a destructor never copies, and has no legal default unless it declares [`new: op = default`](new.md). It cannot be stored in a constant, a union, or an `ext` signature.

`T: drop` accepts only types with a destructor, written or inherited from a field. See [Constraints](constraints.md).

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot declare 'drop' in records that aren't 'own' | A record that is not `own` declares a destructor. |
| Cannot declare destructors in enums | An enum declares a destructor. |
| 'drop' is declared more than once in 'File' | A record declares two destructors. |
| Destructors cannot take parameters | A destructor has parameters. |
| Destructors cannot return values | A destructor declares a return type. |
| Cannot reassign 'self' in destructors | A destructor replaces `self`. |
| Cannot move 'self' in destructors | A destructor moves `self`. |
| Cannot move fields out of values with destructors | A field is moved out of a value whose type has a destructor, outside that destructor and the type's `own self` methods. |
| Cannot use 'drop' except through pointers | `drop` is used on a variable. |
| Cannot move through read-only pointers | `drop` is used through a read-only pointer. |
| Cannot store values with destructors in constants | A constant's type has a destructor. |
| 'hold' requires 'T: drop' | A type without a destructor is used where `T: drop` is required. |

## See also

- [Ownership and destructors](../ownership.md) in the guide
- [`rec`](rec.md), [`new`](new.md), [`own`](own.md), [`defer`](defer.md)
- [Values with destructors](../raw-memory.md#values-with-destructors) in Raw memory
