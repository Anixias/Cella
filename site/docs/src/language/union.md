# `union`

A union stores all of its members in the same memory, so writing one member and reading another reads the same bytes as a different type, as in C.

## Forms

```forms
Name: union
{
	member: Type
	member: Type
	member declarations
}

Name: union impl Trait { ... }
Name[T: ext + default]: union { ... }
```

```forms
Name()
Name(value)
value.member
```

## Rules

- A union is declared like a [record](rec.md), with `union` in place of `rec`. Every member starts at offset 0, and nothing records which member was written last: every member can be read at any time.
- `Name()`, and a `var` declared without a value, give a union with every byte zero.
- `Name(value)` sets the member whose type is exactly the type of `value`, and zeroes the bytes it doesn't cover. The argument's type must be known, so a literal needs a suffix, as in `1u32`: "No constructor for 'Bits' accepts these arguments". With two members of that type: "Conversion to 'Twin' is ambiguous".
- Members are read and written with `.`, like fields. Reading a `bool` member gives `true` for any byte that isn't zero, and reading a `char` member whose bytes aren't a valid character panics when overflow checks are on.
- A union is as large as its largest member, rounded up to a multiple of its alignment, which is the largest alignment of its members.
- A member holds plain data: integers, floats, `bool`, `char`, pointers, `str`, `cstr`, `ext enum` values, and arrays and records made of them. Anything else is an error:
  - a type with a destructor: "Cannot store values with destructors in unions";
  - a type without an all-zero value, such as a function type: "Cannot store values without defaults in unions";
  - a plain enum, or a record with fields the union's module can't see or write: "Cannot store 'Color' values in unions".
- A type parameter used in a member needs the `ext` and `default` [constraints](constraints.md).
- All members share one visibility: "Cannot make union members less visible than other members", "Cannot restrict writes to union members".
- A union can declare constructors, methods, static functions, properties, static fields, constants and conversions. Declaring a constructor removes `Name()` and `Name(value)`, as for records. It can't have `req` members, "Cannot declare required fields in unions", or a destructor, "Cannot declare destructors in unions", and can't be `own`: "Cannot declare 'own' unions".
- Reading a member of a union built from a constant is a constant, with the bits kept exactly.
- A union has the layout of the C union with the same members in the same order, so it can be passed to C by value or through a pointer.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Bits: union
{
	float: f32
	raw: u32
	bytes: array[u8, 4]

	isNegative: get(self) -> bool => (self.raw >> 31) != 0
}

oneBits: const u32 = Bits(1.0f32).raw

main: fun
{
	var bits = Bits()
	bits.float = -2.0
	printf("%x %x %d\n", bits.raw, bits.bytes[3], i32(bits.isNegative))
	printf("%x %zu %zu\n", oneBits, sizeOf(Bits), alignOf(Bits))
}
```

```output
c0000000 c0 1
3f800000 4 4
```

## See also

- [Unions](../unions.md) in the guide
- [`rec`](rec.md), [`enum`](enum.md), [`ext`](ext.md)
- [Records and unions](../calling-c.md#records-and-unions) in Calling C
