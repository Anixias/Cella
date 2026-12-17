# `drop`

`drop: op` declares a destructor, code that runs when a value of its type is destroyed, and `drop *p` destroys the value a pointer points to.

## Forms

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

## Rules

- Only records declare destructors, in their own body, and the record must be an `own rec`: "Cannot declare 'drop' in records that aren't 'own'". Enums, unions, traits and `impl` blocks can't: "Cannot declare destructors in enums". A record has at most one: "'drop' is declared more than once in 'File'".
- A destructor has a block body or an `=>` expression body, takes no parameters, "Destructors cannot take parameters", and returns nothing: "Destructors cannot return values".
- Inside it, `self` is the value being destroyed. It can read and change fields, call methods and pass `@self` on, but can't replace `self`, "Cannot reassign 'self' in destructors", or move it: "Cannot move 'self' in destructors". It can move fields out, and those are skipped when the fields are destroyed afterwards.
- No code calls a destructor by name. A variable's value is destroyed when its scope ends, however it ends, including through `ret`, `break` or `cont`. Values in one scope are destroyed in the reverse of the order they were declared.
- A temporary is destroyed at the end of its statement, in the reverse of the order temporaries were made, and a call result that isn't used is destroyed right away. Assignment destroys the old value after the right side is computed. Module variables are destroyed after `main` returns, in reverse order.
- A value that was moved is destroyed by its new owner. When it was moved on only some paths, the program checks at run time which owner destroys it.
- Destroying a record runs its destructor first, then destroys its fields in the reverse of their declared order. An array destroys its elements from last to first, and an enum the payload of the case it holds. A record without a `drop: op` still destroys the fields that own something.
- A field can't be moved out of a value whose type has a destructor, except in that destructor and in the type's `own self` methods: "Cannot move fields out of values with destructors". When an `own self` method moves a field out, the value's destructor doesn't run, and its other fields are destroyed.
- `drop` on a variable is an error: "Cannot use 'drop' except through pointers". To destroy a variable's value early, put it in a block of its own, assign it a new value, or move it away.
- `drop *p` runs the destructor of the value `p` points to, in place. It needs a pointer that can write: "Cannot move through read-only pointers". Nothing tracks that the memory then holds no value.
- A type with a destructor never copies, has no legal default unless it declares [`new: op = default`](new.md), and can't be stored in a constant, "Cannot store values with destructors in constants", a union or an `ext` signature.
- `T: drop` accepts only types with a destructor, written or inherited from a field: "'hold' requires 'T: drop'". See [Constraints](constraints.md).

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

	drop: op
	{
		printf("close %d\n", self.id)
	}
}

Log: own rec
{
	primary: File
	backup: File

	drop: op
	{
		printf("log %d and %d\n", self.primary.id, self.backup.id)
	}
}

main: fun
{
	val log = Log(File(1), File(2))
	val files = [File(3), File(4)]
	{
		val inner = File(5)
	}

	var current = File(6)
	current = File(7)
	printf("end\n")
}
```

```output
close 5
close 6
end
close 7
close 4
close 3
log 1 and 2
close 2
close 1
```

## See also

- [Ownership and destructors](../ownership.md) in the guide
- [`rec`](rec.md), [`new`](new.md), [`own`](own.md), [`defer`](defer.md)
- [Values with destructors](../raw-memory.md#values-with-destructors) in Raw memory
