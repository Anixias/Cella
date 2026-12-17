# `union`

A union stores all of its members in the same memory, as in C. Writing one member and reading another reads the same bytes as a different type.

```celvi
~ mod example
~
~ use std.io.printLine
~
Bits: union
{
	float: f32
	raw: u32

	isNegative: get(self) -> bool => (self.raw >> 31) != 0
}

main: fun
{
	var bits = Bits()
	bits.float = -2.0
	printLine("{bits.raw:x} {bits.isNegative}")
}
```

```output
c0000000 true
```

## Syntax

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

## Reading and writing

A union is declared like a [record](rec.md), with `union` in place of `rec`. Every member starts at offset 0. Nothing records which member was written last, so every member can be read at any time.

Members are read and written with `.`, like fields. Reading a `bool` member gives `true` for any byte that is not zero. Reading a `char` member whose bytes are not a valid character panics when overflow checks are on.

## Construction

`Name()`, and a `var` declared without a value, give a union with every byte zero.

`Name(value)` sets the member whose type is exactly the type of `value`, and zeroes the bytes it does not cover. The argument's type must be known, so a literal needs a suffix, as in `1u32`. Two members of that type make the construction ambiguous.

Reading a member of a union built from a constant is a constant, with the bits kept exactly.

```celvi
~ mod example
~
~ use std.io.printLine
~
Bits: union
{
	float: f32
	raw: u32
	bytes: array[u8, 4]
}

oneBits: const u32 = Bits(1.0f32).raw

main: fun
{
	val bits = Bits(0x12345678u32)
	printLine("{oneBits:x} {bits.bytes[0]:x}")
}
```

```output
3f800000 78
```

## Member types

A member holds plain data: integers, floats, `bool`, `char`, pointers, `str`, `cstr`, `ext enum` values, and arrays and records made of them. Anything else is an error. That includes a type with a destructor, a type without an all-zero value such as a function type, a plain enum, and a record with fields the union's module cannot see or write.

A type parameter used in a member needs the `ext` and `default` [constraints](constraints.md).

## Other members

A union can declare constructors, methods, static functions, properties, static fields, constants, and conversions. Declaring a constructor removes `Name()` and `Name(value)`, as for records.

A union cannot have `req` members or a destructor, and cannot be `own`. All of its members share one visibility.

## Layout

A union is as large as its largest member, rounded up to a multiple of its alignment. Its alignment is the largest alignment of its members.

A union has the layout of the C union with the same members in the same order. It can be passed to C by value or through a pointer.

```celvi
~ mod example
~
~ use std.io.printLine
~
Packet: union
{
	header: u32
	name: array[u8, 5]
}

main: fun
{
	printLine("{sizeOf(Packet)} {alignOf(Packet)}")
}
```

```output
8 4
```

## Diagnostics

| Message | Cause |
| --- | --- |
| No constructor for 'Bits' accepts these arguments | The argument of `Name(value)` has no known type, or no member has its type. |
| Conversion to 'Twin' is ambiguous | Two members have the type of the argument of `Name(value)`. |
| Cannot store values with destructors in unions | A member's type has a destructor. |
| Cannot store values without defaults in unions | A member's type has no all-zero value. |
| Cannot store 'Color' values in unions | A member is a plain enum, or a record with fields the union's module cannot see or write. |
| Cannot make union members less visible than other members | One member has a narrower visibility than the others. |
| Cannot restrict writes to union members | A member restricts writes, as with `pvt set`. |
| Cannot declare required fields in unions | A member is `req`. |
| Cannot declare destructors in unions | A union declares a destructor. |
| Cannot declare 'own' unions | A union is `own`. |

## See also

- [Unions](../unions.md) in the guide
- [`rec`](rec.md), [`enum`](enum.md), [`ext`](ext.md)
- [Records and unions](../calling-c.md#records-and-unions) in Calling C
