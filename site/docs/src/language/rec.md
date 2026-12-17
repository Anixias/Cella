# `rec`

A record groups named values, its fields, into one type, laid out like a C `struct`.

## Forms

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

## Rules

- Fields go one per line, or on one line separated by commas, each with a name and a type. A field can't have an initial value: "Cannot give fields initial values". Two fields can't share a name: "Field 'x' is declared more than once in 'Point'".
- A record without fields is written with empty braces or with no body, and takes no space.
- A record can't contain itself, directly or through an array: "Field 'next' of type 'Node' causes a cycle in the memory layout". A pointer to itself is fine.
- A record that declares no constructor gets `Name(...)`, which takes one argument per field in declared order, and `Name()`, which zeroes every field. Arguments match fields by position only. Any other count: "No constructor for 'Point' accepts these arguments".
- `Name()` exists only when the record has a legal default: every field's type has one, no field is `req`, and the record declares no constructor and no destructor. A `var` of such a record declared without a value starts zeroed. Otherwise only its fields that have a default start zeroed and can be read at once, and the others must be set before the whole value is used: "Cannot use uninitialized values", "Cannot use partly initialized values".
- `req` before a field's type removes that field's default, so every value must set it. On a type that has no default, such as a `fun` type, it gets the hint "Redundant 'req'".
- Declaring a constructor replaces both built-in ones, as [`new`](new.md) describes.
- Besides fields, a record can declare methods, static functions, properties, static fields, constants, operators, constructors and [conversions](as.md), and an `own rec` a [destructor](drop.md). Types can't be declared inside it: "Cannot nest 'rec' declarations".
- Records have no built-in `==`: "No operation defined for '==' between 'Vec' and 'Vec'". Declare the operator to compare them.
- A record copies when all of its fields copy. An `own rec` moves instead. A record with a destructor must be `own`: "Cannot declare 'drop' in records that aren't 'own'", and so must one with a field that owns a value: "Cannot store owning values in records that aren't 'own'".
- A generic record whose fields have its type parameters' types needs no `own`: each instantiation copies or moves as its type arguments do. A field whose type owns a value whatever the arguments, such as `Option[File]`, still needs it. See [Type parameters](type-parameters.md).
- `rec impl Trait` implements traits in the declaration itself, as [`impl`](impl.md) describes.
- Fields are laid out in declared order and never reordered. Each starts at a multiple of its alignment, and the size is rounded up to a multiple of the largest alignment.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Color: rec
{
	r: u8
	g: u8
	b: u8
	alpha: f32

	gray: fun(level: u8) -> Color => Color(level, level, level, 1)
	brightness: fun(self) -> i32 => (i32(self.r) + i32(self.g) + i32(self.b)) / 3
}

File: rec
{
	handle: req i32
	flags: i32
}

main: fun
{
	val orange = Color(255, 128, 0, 0.5)
	val black = Color()
	printf("%d %d %d\n", orange.brightness(), black.brightness(), Color.gray(90).brightness())

	var file: File
	file.handle = 7
	file.flags = 2
	printf("%d %d %zu\n", file.handle, file.flags, sizeOf(Color))
}
```

```output
127 0 90
7 2 8
```

## See also

- [Records](../records.md) in the guide
- [`new`](new.md), [`drop`](drop.md), [`impl`](impl.md), [`union`](union.md)
- [Methods and properties](../methods.md), [Ownership and destructors](../ownership.md#owning-types)
