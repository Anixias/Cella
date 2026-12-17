# `new`

`new: op` declares a constructor, which builds a value of its type. With a `self` parameter, it declares an explicit conversion out of its type instead.

```celvi
~ mod example
~
~ use std.io.printLine
~
Vec2: rec
{
	x: f32
	y: f32

	new: op(x: f32, y: f32)
	{
		self.x = x
		self.y = y
	}

	new: op(length: f32)
	{
		self = Vec2(length, 0)
	}
}

main: fun
{
	val a = Vec2(3, 4)
	val b = Vec2(2)
	printLine("{a.x} {a.y} {b.x} {b.y}")
}
```

```output
3 4 2 0
```

## Syntax

```forms
new: op(parameter: Type, parameter: Type)
{
	body
}

new: op
{
	body
}

new: op = default

new: op(self) -> Type => value
```

```forms
Name(arguments)
Name()
Type(value)
```

## Declaring constructors

A constructor is a member named `new`, declared as `op` with a block body or an `=>` expression body. It is called with the type's name, as in `Vec2(3, 4)`. A constructor without parameters is written `new: op`, and `new: op()` gets a hint.

A constructor cannot return a value, but a bare `ret` ends it early. A type can have any number of constructors, but no two that one call could reach.

Records and unions declare constructors in their own body, and in an `impl` block in their own module that adds constraints. Enums, trait implementations, and extension blocks cannot declare them.

## Initializing `self`

Inside a constructor, `self` is the value being built. Its fields that have a default start zeroed. Every other field must be set on every path before the constructor ends, and until then `self` cannot be used as a whole.

A constructor can assign `self` as a whole, as in `self = Range(0, high)`. When every field has a default and the record has a destructor, `self` starts as an all-zero value, which is destroyed when it is replaced.

## Built-in constructors

A record that declares no constructor gets two. `Name(...)` takes one argument per field, and `Name()` zeroes every field when the record has a legal default. A union gets `Name()` and `Name(value)`. An enum's values come from its cases instead.

Declaring any constructor removes the built-in ones, for every instantiation of a generic type. `Name()` then exists only if it is declared, and a `var` declared without a value starts uninitialized.

## Default constructors

`new: op = default` declares `Name()` with every field zeroed. It gives the type its legal default back, so a `var` declared without a value starts zeroed again, and the call is a constant. It works with a destructor too.

It takes no parameters, and every field must have a default.

```celvi
~ mod example
~
~ use std.io.printLine
~
Point: rec
{
	x: f32
	y: f32

	new: op = default

	new: op(x: f32, y: f32)
	{
		self.x = x
		self.y = y
	}
}

main: fun
{
	var zero: Point
	const origin = Point()
	val one = Point(1, 1)
	printLine("{zero.x} {origin.y} {one.x}")
}
```

```output
0 0 1
```

## Conversions

A constructor with one parameter is also a conversion into the type, but only when written `Name(value)`.

`new: op(self) -> Type` declares an explicit conversion out of the type, which runs only when written `Type(value)`. It takes only its receiver, which can be `self`, `mut self`, or `own self`, as for [`as`](as.md). Its target cannot be the type itself, and a type cannot declare both an `as` and a `new` conversion to one target.

```celvi
~ mod example
~
~ use std.io.printLine
~
Fixed: rec
{
	raw: i32

	new: op(self) -> f64 => f64(self.raw) / 100
}

main: fun
{
	val price = Fixed(1250)
	printLine("{f64(price)}")
}
```

```output
12.5
```

## Constraints

`T: new` and `T: new(Type)` accept types with a matching constructor, field-by-field constructor, or `new` conversion. See [Constraints](constraints.md).

## Diagnostics

| Message | Cause |
| --- | --- |
| Redundant '()' | A constructor without parameters is written `new: op()`. This is a hint. |
| Constructors cannot return values | A constructor declares a return type. |
| 'Meters.new' overloads cannot accept the same arguments | One call could reach two constructors. |
| Cannot declare constructors in enums | An enum declares a constructor. |
| Cannot declare constructors in trait impls | A trait implementation declares a constructor. |
| Cannot declare constructors in extension blocks | An extension declares a constructor. |
| Cannot leave fields uninitialized | A field without a default is not set on every path. |
| 'id' is uninitialized | A note on the message above names the field. |
| Cannot use partly initialized values | `self` is used as a whole before every field is set. |
| Cannot use 'default' on constructors with parameters | `new: op = default` has parameters. |
| Cannot use 'default' when fields have no default | `new: op = default` is on a type with a field that has no default. |
| Cannot convert type 'Fixed' to 'i32' | A `new` conversion is used without being written out. |
| Cannot take parameters in 'new' operators with 'self' | A `new` conversion takes parameters besides its receiver. |

## See also

- [Constructors](../records.md#constructors) in the guide
- [`rec`](rec.md), [`drop`](drop.md), [`as`](as.md), [Conversions](conversions.md)
- [`new` out of a type](../conversions.md#new-out-of-a-type), [Legal defaults](../records.md#legal-defaults)
