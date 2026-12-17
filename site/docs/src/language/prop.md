# `prop`, `get` and `set`

A property is a member that is used like a field. It runs a getter when it is read and a setter when it is written.

```celvi
~ mod example
~
~ use std.io.printLine
~
Temperature: rec
{
	kelvin: f64

	celsius: prop f64
	{
		get(self) => self.kelvin - 273.15
		set(mut self, value) => self.kelvin = value + 273.15
	}
}

main: fun
{
	var room = Temperature(293.15)
	room.celsius += 5
	printLine("{room.celsius:f1} {room.kelvin:f2}")
}
```

```output
25.0 298.15
```

## Syntax

```forms
name: prop Type
{
	get(self) => expression
	set(mut self, value)
	{
		body
	}
}
```

```forms
name: get(self) -> Type => expression
name: set(mut self, value: Type) => expression
name: get -> Type => expression
```

```forms
name: const prop Type { accessors }
name: const get(self) -> Type => expression
```

## Getters and setters

Properties are members of types. Reading `value.name` calls the getter, and `value.name = x` calls the setter with `x`. A compound assignment such as `value.name += x` calls the getter, then the setter with the result.

A `prop` has one getter and one setter. Their types can be left out, since they come from the property's type, and types that are written must match it.

A getter takes nothing but its receiver. A setter takes exactly one value and returns nothing.

A property is not stored, so it has no address. An assignment to a property gives no value.

## Single accessors

A property with one accessor is a standalone `get` or `set` member, with its types written out. A getter-only property cannot be written. A setter-only property cannot be read, even by a compound assignment.

A name has one member. Two standalone accessors with the same name, or a property and a field with the same name, are an error reported at both.

## Receivers

An accessor's receiver is `self`, `mut self`, or `own self` for a type that copies. A getter with `mut self` can only be read on a value that can change.

An accessor without a receiver is static and is used through the type's name, as in `Unit.count`. A `prop`'s two accessors are both static or both not.

```celvi
~ mod example
~
~ use std.io.printLine
~
Unit: rec
{
	created: var i32 = 0

	count: get -> i32 => created

	hp: i32

	new: op(hp: i32)
	{
		self.hp = hp
		created += 1
	}
}

main: fun
{
	val first = Unit(30)
	val second = Unit(20)
	printLine("{Unit.count} {first.hp + second.hp}")
}
```

```output
2 50
```

## Visibility

`pvt` or `mod` before `prop`, `get`, or `set` restricts the whole member. In a `prop`, one accessor can be restricted instead. A `pvt set` makes the property read-only outside the type, and a `pvt get` makes it write-only.

A field that should only be read outside its type needs no property. `count: pvt set usize` does that, as [Visibility](visibility.md) describes.

## Constant accessors

`const get` and `const set` make an accessor constant, so it can be used in constants and constant functions. `const prop` makes both accessors constant, and `const` on an accessor of a `const prop` is redundant. A constant function cannot use an accessor that is not constant.

```celvi
~ mod example
~
~ use std.io.printLine
~
Bits: rec
{
	value: u16

	low: const get(self) -> u8 => u8(self.value & 0xFF)
}

lowByte: const u8 = Bits(0x1234).low

main: fun
{
	printLine("{lowByte:x}")
}
```

```output
34
```

## Diagnostics

| Message | Cause |
| --- | --- |
| 'health' needs a setter | A `prop` has no setter. |
| 'mana' needs a getter | A `prop` has no getter. |
| 'get' is declared more than once in 'health' | A `prop` has two getters or two setters. |
| 'get' must return 'i32' | A getter's written type does not match the property's type. |
| 'value' must be 'i32' | A setter's written value type does not match the property's type. |
| Cannot reassign read-only properties | A getter-only property is written. |
| Cannot read write-only properties | A setter-only property is read, even by a compound assignment. |
| 'hp' is declared more than once in 'Unit' | Two standalone accessors, or a property and a field, share a name. |
| Getters cannot take parameters | A getter takes something besides its receiver. |
| Setters must take one parameter | A setter does not take exactly one value. |
| Setters cannot return values | A setter returns a value. |
| Cannot modify values | A getter with `mut self` is read on a value that cannot change. |
| Cannot combine static and instance accessors | One accessor of a `prop` has a receiver and the other does not. |
| Cannot take the address of properties | `@` is used on a property. |
| 'hero.health = 5' doesn't return a value | An assignment to a property is used as a value. |
| Redundant 'const' | `const` is on an accessor of a `const prop`. This is a hint. |
| Cannot read 'Bits.low' in constant functions | A constant function uses an accessor that is not constant. |

## See also

- [Properties](../methods.md#properties) in the guide
- [Constant properties](../constant-functions.md#properties) in the guide
- [Visibility](visibility.md), [`fun`](fun.md)
