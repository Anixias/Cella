# Type metadata

Code can look at a type's shape while it compiles: its name, its fields and the attributes written on them. A loop over a type's fields is written once and works for every record, so saving, loading, comparing, printing or editing a record doesn't need a line of code per field.

## `typeOf`

`typeOf(T)` describes a type. Its `name` is the type's name as a string, and `fields.length` counts its fields:

```celvi
~ mod example
~
~ use std.io.printLine
~
Player: rec
{
	name: str
	health: i32
	speed: f32
}

main: fun
{
	printLine("{typeOf(Player).name} has {typeOf(Player).fields.length} fields")
}
```

```output
Player has 3 fields
```

The description only exists while compiling. Its parts can be read anywhere, but the description itself can't be stored or passed on:

```celvi error
~ mod example
~
~ Player: rec
~ {
~ 	health: i32
~ }
~
main: fun
{
	val info = typeOf(Player)
}
```

```errors
Cannot use 'typeOf(Player)' at run time
```

In a generic function, `typeOf(T)` describes whatever type `T` stands for in each compiled copy, so `typeOf(T).name` is `"Player"` in one copy and `"Box[i32]"` in another.

## Looping over fields

A `for` loop over `typeOf(T).fields` runs once for each field, in the order they're declared. `field.name` is the field's name, and `for field, i in` also gives its position:

```celvi
~ mod example
~
~ use std.io.printLine
~
Player: rec
{
	name: str
	health: i32
	speed: f32
}

main: fun
{
	for field, i in typeOf(Player).fields
		printLine("{i}: {field.name}")
}
```

```output
0: name
1: health
2: speed
```

The compiler writes the loop's body out once per field. `break`, `cont` and `ret` work as in any loop, and labels work too.

Like the description, `field` itself only exists while compiling: it can't be stored, passed on or used in a lambda.

## Reaching a field

`field.of(value)` is that field of `value`. Each field can have a different type, so the loop's body is checked once, without knowing which type it has. To use the field, ask whether its type implements a trait:

```celvi
~ mod example
~
~ use std.io.printLine
~
Show: trait
{
	show: fun(self) -> str
}

i32: impl Show
{
	show: fun(self) -> str => "a number"
}

str: impl Show
{
	show: fun(self) -> str => "some text"
}

Player: rec
{
	name: str
	health: i32
	speed: f32
}

main: fun
{
	val player = Player("Ada", 100, 2.5)
	for field in typeOf(Player).fields
	{
		if field.of(player) is Show shown
			printLine("{field.name} is {shown.show()}")
		else
			printLine("{field.name} can't be shown")
	}
}
```

```output
name is some text
health is a number
speed can't be shown
```

Inside the `if`, `shown` is the field, known to implement `Show`. A field whose type doesn't implement the trait skips that branch, so `speed` takes the `else`. Without the test, the field's type has no members at all:

```celvi error
~ mod example
~
~ use std.io.printLine
~
Point: rec
{
	x: i32
	y: i32
}

main: fun
{
	val point = Point(1, 2)
	for field in typeOf(Point).fields
		printLine("{field.of(point)}")
}
```

```errors
'typeOf(Point).fields[i].type' doesn't implement 'Display'
```

The test also holds for the rest of the `if`: there, the field of any value is known to implement the trait. That's how two values are compared field by field:

```celvi
~ mod example
~
~ use std.io.printLine
~
Same: trait
{
	same: fun(self, other: Self) -> bool
}

i32: impl Same
{
	same: fun(self, other: i32) -> bool => self == other
}

Point: rec
{
	x: i32
	y: i32
}

equal[T]: fun(left: T, right: T) -> bool
{
	for field in typeOf(T).fields
	{
		if field.of(left) is Same value
		{
			if !value.same(field.of(right))
				ret false
		}
	}

	ret true
}

main: fun
{
	printLine("{equal(Point(1, 2), Point(1, 2))} {equal(Point(1, 2), Point(1, 3))}")
}
```

```output
true false
```

`is Show @shown` gives a pointer that can change the field, as with [trait objects](trait-objects.md#testing-the-type). `field.of` takes the value or a pointer to it, and the field follows the same rules as a field written by name.

## Traits that loop over `Self`

A trait's default can loop over the fields of `Self`. A record that implements the trait without giving the member gets the default, so one word in the record's declaration is all it takes:

```celvi
~ mod example
~
~ use std.io.print
~ use std.io.printLine
~
Describe: trait
{
	describe: fun(self)
	{
		print("{typeOf(Self).name}(")
		for field, i in typeOf(Self).fields
		{
			if i > 0
				print(", ")

			print("{field.name}: ")
			if field.of(self) is Describe value
				value.describe()
			else
				print("?")
		}

		print(")")
	}
}

i32: impl Describe
{
	describe: fun(self) => print("{self}")
}

f32: impl Describe
{
	describe: fun(self) => print("{self}")
}

Vec2: rec impl Describe
{
	x: f32
	y: f32
}

Player: rec impl Describe
{
	health: i32
	position: Vec2
}

main: fun
{
	Player(100, Vec2(1.5, 2)).describe()
	printLine("")
}
```

```output
Player(health: 100, position: Vec2(x: 1.5, y: 2))
```

`i32` and `f32` give their own `describe`, while `Vec2` and `Player` take the default.

## Attributes

An attribute attaches a value to a field. It's written on its own line before the field, after `#`, and it's any record or enum value that can be a constant:

```celvi
~ mod example
~
~ use std.io.printLine
~
Range: rec
{
	low: f32
	high: f32
}

Hidden: rec

Player: rec
{
	#Range(0, 100)
	health: i32

	#Hidden
	cooldown: f32
	speed: f32
}

main: fun
{
	for field in typeOf(Player).fields
	{
		if field is Hidden
			cont

		if field is Range range
			printLine("{field.name} from {range.low} to {range.high}")
		else
			printLine(field.name)
	}
}
```

```output
health from 0 to 100
speed
```

`field is Range range` tests for a `Range` on the field and names its value, read-only. `field is Hidden` only tests. A record with no fields, such as `Hidden`, is written without parentheses.

The compiler knows nothing about these records. `Range` and `Hidden` are ordinary declarations, and the code that reads them decides what they mean.

Each attribute is a constant, worked out once where it's written. Only fields take attributes, and a field takes one of each type:

```celvi error
~ mod example
~
Range: rec
{
	low: f32
	high: f32
}

Token: own rec
{
	id: i32
}

limit: var f32 = 3

Player: rec
{
	#Range(0, 100)
	#Range(1, 2)
	health: i32

	#Token(1)
	#Range(limit, 10)
	speed: f32
}

main: fun
{
}
```

```errors
'Range' is given more than once
'Range' is given more than once
Cannot use 'own' types as attributes
Attributes must be constants
```

## Private fields

A loop lists a type's `pvt` fields only where its own code could read them: in the type's own members, and in a trait's default that the type implements. Anywhere else, listing them is an error, so a field is never quietly left out:

```celvi error
~ mod example
~
Player: rec
{
	health: i32
	cooldown: pvt f32
}

count[T]: fun -> i32
{
	var total = 0
	for field in typeOf(T).fields
		total += 1

	ret total
}

main: fun
{
	for field in typeOf(Player).fields
	{
	}

	val total = count[Player]()
}
```

```errors
Cannot list the fields of 'Player'
Cannot list the fields of 'Player'
```

## Limits

- Loops over fields can't be used in constant functions.
- `match` can't take a field, so attributes are tested one at a time with `is`.
- Unions have no fields to list, since nothing says which one holds a value.
- Only fields take attributes.
