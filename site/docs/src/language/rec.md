# `rec`

A record groups named values, its fields, into one type, laid out like a C `struct`.

```celvi
~ mod example
~
~ use std.io.printLine
~
Point: rec
{
	x: i32
	y: i32

	sum: fun(self) -> i32 => self.x + self.y
}

main: fun
{
	val point = Point(3, 4)
	printLine("{point.x} {point.y} {point.sum()}")
}
```

```output
3 4 7
```

## Syntax

```forms
Name: rec
{
	field: Type
	field: req Type
	member declarations
}

Name: rec { field: Type, field: Type }

Name: rec

Name: own rec { ... }
Name[T]: rec { ... }
Name: rec impl Trait { ... }
```

```forms
Name(value, value)
Name()
value.field
```

## Fields

Fields go one per line, or on one line separated by commas. Each field has a name and a type, and no initial value. Two fields cannot share a name.

A record with no fields has empty braces or no body, and takes no space.

A record cannot contain itself, directly or through an array. A pointer to itself is allowed.

## Construction

A record that declares no constructor has two. `Name(...)` takes one argument per field, matched to the fields by position in declared order. `Name()` zeroes every field.

```celvi
~ mod example
~
~ use std.io.printLine
~
Size: rec { width: i32, height: i32 }

main: fun
{
	val size = Size(3, 4)
	val empty = Size()
	printLine("{size.width}x{size.height} {empty.width}x{empty.height}")
}
```

```output
3x4 0x0
```

Declaring a constructor replaces both, as [`new`](new.md) describes.

## Default values

`Name()` exists only when the record has a legal default: every field's type has one, no field is `req`, and the record declares no constructor and no destructor. A `var` of such a record declared without a value starts zeroed.

In any other record, only the fields that have a default start zeroed. The others must be set before the whole value is used.

`req` before a field's type removes that field's default, so every value must set it. On a type that has no default, such as a `fun` type, `req` is redundant.

```celvi
~ mod example
~
~ use std.io.printLine
~
File: rec
{
	handle: req i32
	flags: i32
}

main: fun
{
	var file: File
	file.handle = 7
	printLine("{file.handle} {file.flags}")
}
```

```output
7 0
```

## Members

Besides fields, a record can declare methods, static functions, properties, static fields, constants, operators, constructors, and [conversions](as.md). An `own rec` can also declare a [destructor](drop.md). Types cannot be declared inside a record.

`rec impl Trait` implements traits in the declaration itself, as [`impl`](impl.md) describes.

Records have no built-in `==`. A record that needs one declares it as an [operator](op.md).

## Copying and ownership

A record copies when all of its fields copy. An `own rec` moves instead. A record with a destructor, or with a field that owns a value, must be `own`.

A generic record whose fields have its type parameters' types needs no `own`. Each instantiation copies or moves as its type arguments do. A field whose type owns a value whatever the arguments, such as `Option[File]`, still needs it. See [Type parameters](type-parameters.md).

## Layout

Fields are laid out in declared order and never reordered. Each field starts at a multiple of its alignment, and the size is rounded up to a multiple of the largest alignment.

```celvi
~ mod example
~
~ use std.io.printLine
~
Color: rec
{
	r: u8
	g: u8
	b: u8
	alpha: f32
}

main: fun
{
	printLine("{sizeOf(Color)} {alignOf(Color)}")
}
```

```output
8 4
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot give fields initial values | A field has an initial value. |
| Field 'x' is declared more than once in 'Point' | Two fields share a name. |
| Field 'next' of type 'Node' causes a cycle in the memory layout | A record contains itself, directly or through an array. |
| No constructor for 'Point' accepts these arguments | A construction has the wrong number of arguments. |
| Cannot use uninitialized values | A field without a default is read before it is set. |
| Cannot use partly initialized values | The whole value is used before every field is set. |
| Redundant 'req' | `req` is on a type that has no default. This is a hint. |
| Cannot nest 'rec' declarations | A type is declared inside a record. |
| No operation defined for '==' between 'Vec' and 'Vec' | Two records are compared without a declared `==`. |
| Cannot declare 'drop' in records that aren't 'own' | A record that is not `own` declares a destructor. |
| Cannot store owning values in records that aren't 'own' | A record that is not `own` has a field that owns a value. |

## See also

- [Records](../records.md) in the guide
- [`new`](new.md), [`drop`](drop.md), [`impl`](impl.md), [`union`](union.md)
- [Methods and properties](../methods.md), [Ownership and destructors](../ownership.md#owning-types)
