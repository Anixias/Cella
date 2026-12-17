# `prop`, `get` and `set`

A property is a member that is used like a field, but runs a getter when it's read and a setter when it's written.

## Forms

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

## Rules

- Properties are members of types. Reading `value.name` calls the getter, `value.name = x` calls the setter with `x`, and a compound assignment such as `value.name += x` calls the getter, then the setter with the result.
- A `prop` has a getter and a setter, each once: "'health' needs a setter", "'mana' needs a getter", "'get' is declared more than once in 'health'". Their types can be left out, since they come from the property's type, and types that are written must match it: "'get' must return 'i32'", "'value' must be 'i32'".
- A property with one accessor is a standalone `get` or `set` member, with its types written out. A getter-only property can't be written, "Cannot reassign read-only properties", and a setter-only one can't be read, compound assignments included: "Cannot read write-only properties".
- A name has one member: two standalone accessors with the same name, or a property and a field, are reported at both: "'hp' is declared more than once in 'Unit'".
- A getter takes nothing but its receiver, and a setter takes exactly one value and returns nothing: "Getters cannot take parameters", "Setters must take one parameter", "Setters cannot return values".
- An accessor's receiver is `self`, `mut self`, or `own self` for a type that copies. A getter with `mut self` can only be read on a value that can change: "Cannot modify values".
- An accessor without a receiver is static and is used through the type's name, as in `Unit.count`. A `prop`'s two accessors are both static or both not: "Cannot combine static and instance accessors".
- A property isn't stored, so it has no address, "Cannot take the address of properties", and an assignment to it gives no value: "'hero.health = 5' doesn't return a value".
- `pvt` or `mod` before `prop`, `get` or `set` restricts the whole member. In a `prop`, one accessor can be restricted instead: a `pvt set` makes the property read-only outside the type, and a `pvt get` makes it write-only. A field that should only be read outside its type needs no property: `count: pvt set usize` (see [Visibility](visibility.md)).
- `const get` and `const set` make an accessor constant, so it can be used in constants and constant functions, and `const prop` makes both constant; `const` on an accessor of a `const prop` gets the hint "Redundant 'const'". A constant function can't use an accessor that isn't constant: "Cannot read 'Bits.low' in constant functions".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Unit: rec
{
	created: var i32 = 0

	count: get -> i32 => created

	hp: pvt i32
	maxHp: i32

	health: prop i32
	{
		get(self) => self.hp
		set(mut self, value)
		{
			if value < 0
				self.hp = 0
			else if value > self.maxHp
				self.hp = self.maxHp
			else
				self.hp = value
		}
	}

	isAlive: const get(self) -> bool => self.hp > 0

	new: op(maxHp: i32)
	{
		self.hp = maxHp
		self.maxHp = maxHp
		created += 1
	}
}

main: fun
{
	var hero = Unit(30)
	hero.health -= 50
	printf("%d %d\n", hero.health, i32(hero.isAlive))
	hero.health = 500
	printf("%d %d\n", hero.health, Unit.count)
}
```

```output
0 0
30 1
```

## See also

- [Properties](../methods.md#properties) in the guide
- [Constant properties](../constant-functions.md#properties) in the guide
- [Visibility](visibility.md), [`fun`](fun.md)
