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
Cannot use 'typeOf[Player]' at run time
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
'field.type' doesn't implement 'Display'
```

The test also holds for the rest of the `if`: there, the field of any value is known to implement the trait. That's how two values are compared field by field:

```celvi
~ mod example
~
~ use std.io.printLine
~
Same: trait req copy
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

`field.of` takes the value or a pointer to it, and the field follows the same rules as a field written by name.

## Changing fields

`field.of(value)` is read-only, since some fields can't be changed where the loop is. `field.isWritable` tests whether this one can. Wherever the test is known to have passed, `field.of(value)` can be changed, and `is Zero @zero` gives a pointer that changes the field, as with [trait objects](trait-objects.md#testing-the-type). A `pvt set` field can be read anywhere, but changed only by its type, so `clear` skips it:

```celvi
~ mod example
~
~ use std.io.printLine
~
Zero: trait
{
	zero: fun(mut self)
}

i32: impl Zero
{
	zero: fun(mut self)
	{
		self = 0
	}
}

Player: rec
{
	health: i32
	gold: pvt set i32

	filled: fun -> Player => Player(5, 9)
}

clear[T]: fun(value: ptr[T])
{
	for field in typeOf(T).fields
	{
		if field.isWritable && field.of(*value) is Zero @zero
			zero.zero()
	}
}

main: fun
{
	var player = Player.filled()
	clear(@player)
	printLine("{player.health} {player.gold}")
}
```

```output
0 9
```

A test is known to have passed by the same rules as the bindings of [`is`](language/is.md#scope-of-bindings): in the body of its `if`, after `&&`, in the `else` of a test under `!`, and in the rest of a block after an `if` that leaves. `if !field.isWritable cont` at the top of a loop makes every field of the rest of the body changeable.

A field passed on by value would be moved out of its value, which is an error unless its type is known to copy. `Same` above requires `copy`, so inside `is Same`, `field.of(right)` is copied. Changing a field without the test is an error too:

```celvi error
~ mod example
~
Point: rec
{
	x: i32
	y: i32
}

copy[T]: fun(target: ptr[T], source: T)
{
	for field in typeOf(T).fields
		field.of(*target) = field.of(source)
}
~
~ main: fun
~ {
~ }
```

```errors
Cannot change 'field.of(*target)'
Cannot move values out of 'T'
```

## Testing constraints

A type or a description followed by `:` and [constraints](language/constraints.md) tests whether the type meets them, written as after a type parameter's `:`. Where a test on `field.type` is known to have passed, the field's type meets the constraints, so inside `field.type: copy`, `field.of(value)` is copied:

```celvi
~ mod example
~
~ use std.io.printLine
~
Log: own rec
{
	count: i32
}

Settings: own rec
{
	volume: i32
	log: Log
	speed: f32
}

copyValues[T]: fun(target: ptr[T], source: imm[T])
{
	for field in typeOf(T).fields
	{
		if field.isWritable && field.type: copy
			field.of(*target) = field.of(*source)
	}
}

main: fun
{
	var current = Settings(1, Log(7), 1.5)
	val saved = Settings(9, Log(3), 2)
	copyValues(@current, @saved)
	printLine("{current.volume} {current.log.count} {current.speed}")
}
```

```output
9 7 2
```

Anything that can follow a type parameter's `:` can follow the colon, such as `copy + default`, `new(i32)`, `enum(u8)`, a trait or `const Hash`. A test on `T` itself works the same way: where it's known to have passed, every `T` meets the constraints, including values declared before the test:

```celvi
~ mod example
~
~ use std.io.printLine
~
Log: own rec
{
	count: i32
}

read[T]: fun(value: imm[T], fallback: T) -> T
{
	if T: copy
		ret *value

	ret fallback
}

main: fun
{
	val number = 7
	val log = Log(1)
	printLine("{read(@number, 0)} {read(@log, Log(2)).count}")
}
```

```output
7 2
```

A record or enum can follow the colon too. `C: Box[V]` holds when `C` is some `Box`, and where it holds, `C` is that `Box`. In a test's brackets, a name that doesn't name anything else declares a type parameter, as it does in a [bound](language/type-parameters.md#parameters-declared-in-bounds), and takes the type found there. Here `V` is the type each `Box` holds:

```celvi
~ mod example
~
~ use std.fmt.Display
~ use std.io.printLine
~
Box[T]: rec
{
	value: T
}

Inventory: rec
{
	gold: Box[i32]
	title: Box[str]
	weight: f32
}

unbox[T]: fun(value: imm[T])
{
	for field in typeOf(T).fields
	{
		if field.type: Box[V: Display]
			printLine("{field.name}: {field.of(*value).value}")
	}
}

main: fun
{
	val inventory = Inventory(Box[i32](40), Box[str]("Satchel"), 2.5)
	unbox(@inventory)
}
```

```output
gold: 40
title: Satchel
```

A declared name can take constraints, such as `V: Display`, and exists only where the test is known to have passed. A name that already names a type tests for that type, and `_` matches any argument without naming it. The same works for traits, as in `T: Iterator[Item]` or `field.of(value) is Iterator[Item] items`, where `Item` is the type the implementation gives.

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

An attribute attaches a value to a field, a type or an enum case. It's written on its own line before the declaration, after `#`, and it's any record or enum value that can be a constant:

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

Each attribute is a constant, worked out once where it's written. A declaration takes one attribute of each type:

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

### On types

An attribute before a record or an enum belongs to the type. `T is Attribute name` reads it, and `field.type` describes a field's type, so a loop can read the attributes of each field's type too:

```celvi
~ mod example
~
~ use std.io.printLine
~
SaveName: rec
{
	text: str
}

#SaveName("hero")
Player: rec
{
	health: i32
}

Score: rec
{
	value: i32
}

Game: rec
{
	player: Player
	score: Score
}

savedName[T]: fun -> str
{
	if T is SaveName name
		ret name.text

	ret typeOf(T).name
}

main: fun
{
	printLine("{savedName[Player]()} {savedName[Score]()}")
	for field in typeOf(Game).fields
	{
		if field.type is SaveName name
			printLine("{field.name} is saved as {name.text}")
		else
			printLine("{field.name} is a {field.type.name}")
	}
}
```

```output
hero Score
player is saved as hero
score is a Score
```

`field.type` describes the field's type, as `typeOf` does, fields included, so loops over fields can nest.

### Lists of values

A declaration takes one attribute of each type, so an attribute that holds several values points at them. A pointer in a constant points at data stored once in the program ([Pointers in constants](language/const.md#pointers-in-constants)), and a `View` converts from a pointer to an array:

```celvi
~ mod example
~
~ use std.View
~ use std.io.printLine
~
Choices: rec
{
	names: View[str]
}

Settings: rec
{
	#Choices(@["low", "medium", "high"])
	quality: i32

	#Choices(@["off", "on"])
	shadows: i32
}

main: fun
{
	for field in typeOf(Settings).fields
	{
		if field is Choices choices
		{
			for name in choices.names
				printLine("{field.name}: {name}")
		}
	}
}
```

```output
quality: low
quality: medium
quality: high
shadows: off
shadows: on
```

### Generic attributes

An attribute can be generic. A test names its arguments the way a constraint test does: a name that doesn't name anything else declares a type parameter, which is the attribute's argument wherever the test is known to have passed. This lets one loop read attributes whose arguments differ from method to method:

```celvi
~ mod example
~
~ use std.View
~ use std.io.printLine
~
Cases[C]: rec
{
	items: View[C]
}

Pair: rec
{
	left: i32
	right: i32
}

MathTests: rec
{
	#Cases(@[Pair(1, 2), Pair(2, 3)])
	adds: fun(self, pair: Pair)
	{
		printLine("{pair.left} + {pair.right} = {pair.left + pair.right}")
	}

	#Cases(@[1, 4, 9])
	squares: fun(self, n: i32)
	{
		printLine("{n} squared is {n * n}")
	}
}

run[T: default]: fun
{
	var tests = T()
	for method in typeOf(T).methods
	{
		if method is Cases[C: copy] cases && method.type: fun[C]
		{
			for case in cases.items
				method.of(tests)(case)
		}
	}
}

main: fun
{
	run[MathTests]()
}
```

```output
1 + 2 = 3
2 + 3 = 5
1 squared is 1
4 squared is 16
9 squared is 81
```

`C` is `Pair` for `adds` and `i32` for `squares`. The test holds only when `C` copies, since reading a `View` copies its items, and `method.type: fun[C]` holds only when the method takes one `C`. A name that already names a type tests for that exact argument, and `_` matches any argument, as in `method is Cases[_] cases`.

## Enum cases

A loop over `typeOf(E).cases` runs once for each case of an enum, in declaration order. `case.name` is the case's name, `case.value` is the case itself, and attributes written before a case are read with `case is Attribute name`:

```celvi
~ mod example
~
~ use std.io.printLine
~
Legacy: rec
{
	name: str
}

Color: enum
{
	red

	#Legacy("verde")
	green
	blue
}

caseName[E: enum]: fun(value: E) -> str
{
	for case in typeOf(E).cases
	{
		if value == case.value
			ret case.name
	}

	ret "none"
}

main: fun
{
	printLine("{caseName(Color.green)}")
	for case in typeOf(Color).cases
	{
		if case is Legacy legacy
			printLine("{case.name} was {legacy.name}")
	}
}
```

```output
green
green was verde
```

Types other than enums have no cases, so the loop doesn't run.

### Payloads

A case's payload is listed like the fields of a record. `value is case` tests whether a value is that case, and where the test is known to have passed, a loop over `case.fields` reaches the payload with `field.of(value)`:

```celvi
~ mod example
~
~ use std.fmt.Display
~ use std.io.printLine
~
Shape: enum
{
	empty
	circle(radius: f64)
	rect(width: f64, height: f64)
}

describe[E]: fun(value: E)
{
	for case in typeOf(E).cases
	{
		if !(value is case)
			cont

		printLine(case.name)
		for field in case.fields
		{
			if field.of(value) is Display shown
				printLine("  {field.name} = {shown}")
		}
	}
}

main: fun
{
	describe(Shape.rect(2.5, 4))
	describe(Shape.empty)
}
```

```output
rect
  width = 2.5
  height = 4
empty
```

`case.value` is the case with each payload value set to its default, so it needs every payload type to have one. `case.hasDefault` tests that; for an enum without payloads, a concrete one or a type parameter with the [`enum`](generics.md#enum) constraint, `case.value` needs no test. A variable that starts as `case.value` is known to be that case, so its payload can be filled in:

```celvi
~ mod example
~
~ use std.io.printLine
~
Shape: enum
{
	empty
	circle(radius: f64)
	rect(width: f64, height: f64)
}

Fill: trait
{
	fill: fun(mut self, size: f64)
}

f64: impl Fill
{
	fill: fun(mut self, size: f64)
	{
		self = size
	}
}

make[E]: fun(name: str, size: f64, target: ptr[E])
{
	for case in typeOf(E).cases
	{
		if case.name == name && case.hasDefault
		{
			var result = case.value
			for field in case.fields
			{
				if field.isWritable && field.of(result) is Fill @slot
					slot.fill(size)
			}

			*target = result
		}
	}
}

main: fun
{
	var shape = Shape.empty
	make("rect", 3, @shape)
	if shape is rect(val width, val height)
		printLine("{width} by {height}")
}
```

```output
3 by 3
```

## Matching

`match` takes a field, a case or a type description, with attribute types as arms, and a field's value, with traits as arms. The first arm that holds runs, and a `match` expression needs an `else`:

```celvi
~ mod example
~
~ use std.io.printLine
~
Hidden: rec

Range: rec
{
	low: i32
	high: i32
}

Player: rec
{
	#Hidden
	id: i32

	#Range(0, 10)
	speed: i32

	name: str
}

main: fun
{
	for field in typeOf(Player).fields
	{
		match field
		{
			Hidden => cont
			Range range => printLine("{field.name} in {range.low}..{range.high}")
			else => printLine(field.name)
		}
	}
}
```

```output
speed in 0..10
name
```

## Constants

Everything a description gives is a constant: names, lengths, indexes, case values and the results of tests. A `const` can hold one, and loops over fields, cases and type arguments run in [constant functions](constant-functions.md):

```celvi
~ mod example
~
~ use std.io.printLine
~
Weight: rec
{
	value: i32
}

Crate: rec
{
	#Weight(5)
	items: i32

	label: str
}

totalWeight[T]: const fun -> i32
{
	var total = 0
	for field in typeOf(T).fields
	{
		if field is Weight weight
			total += weight.value
		else
			total += 1
	}

	ret total
}

weight: const i32 = totalWeight[Crate]()

main: fun
{
	printLine("{weight}")
}
```

```output
6
```

A constant function can call a field's trait members only if they can run while compiling. `field.of(value) is const Trait name` holds only for field types with an `impl const Trait`, and skips the others.

## Type arguments

A loop over `typeOf(T).typeArguments` runs once for each generic argument of the type. Its variable is the argument itself, named like a type parameter, so `typeOf(A)` describes it:

```celvi
~ mod example
~
~ use std.io.printLine
~
Pair[A, B]: rec
{
	first: A
	second: B
}

main: fun
{
	for A, i in typeOf(Pair[i32, str]).typeArguments
		printLine("{i}: {typeOf(A).name}")
}
```

```output
0: i32
1: str
```

A value argument, such as the `4` of `Grid[u8, 4]`, is listed too. `typeOf(A).isValue` tests for one, and where it's known to hold, `typeOf(A).value` is the value, an integer that takes the type its context needs, and `typeOf(A).type` describes the value parameter's type. Where it's known not to hold, `A` is a type that code can use, as in `sizeOf(A)`. Arrays list their element type and length, and pointers their target type:

```celvi
~ mod example
~
~ use std.io.printLine
~
Grid[T, const size: usize]: rec
{
	cells: array[T, size]
}

show[T]: fun
{
	for A in typeOf(T).typeArguments
	{
		if typeOf(A).isValue
			printLine("value {typeOf(A).value} of {typeOf(A).type.name}")
		else
			printLine("type {typeOf(A).name}, {sizeOf(A)} bytes")
	}
}

main: fun
{
	show[Grid[u8, 4]]()
	show[array[f32, 2]]()
}
```

```output
type u8, 1 bytes
value 4 of usize
type f32, 4 bytes
value 2 of usize
```

## Comparing types

`==` and `!=` between two types tell whether they're the same type, as a constant. With a loop over a module's types, that's enough to number types, as a network protocol does for its messages:

```celvi
~ mod example
~
~ use std.io.printLine
~
Message: rec

#Message
Login: rec

Helper: rec

#Message
Chat: rec

idOf[P]: const fun -> i32
{
	var id = 0
	for T in modOf(example).types
	{
		if T is Message
		{
			if T == P
				ret id
			
			id += 1
		}
	}

	ret -1
}

main: fun
{
	const login = idOf[Login]()
	const chat = idOf[Chat]()
	printLine("{login} {chat}")
}
```

```output
0 1
```

## Functions and methods

A loop over `typeOf(T).functions` runs once for each static function of the type, and a loop over `typeOf(T).methods` once for each method. Like fields, each has a `name`, attributes, and a `type`, here the function's type without its receiver. A constraint test on that type says how the function can be called, and inside it, `function.value(...)` calls a static function and `method.of(value)(...)` calls a method on a value:

```celvi
~ mod example
~
~ use std.io.printLine
~
Test: rec

ScoreTests: rec
{
	total: i32

	#Test
	adds: fun(mut self)
	{
		self.total = 2 + 3
		printLine("adds: {self.total == 5}")
	}

	#Test
	startsEmpty: fun(self)
	{
		printLine("startsEmpty: {self.total == 0}")
	}

	double: fun(self, x: i32) -> i32 => x * 2
}

run[T: default]: fun
{
	for method in typeOf(T).methods
	{
		if method is Test && method.type: fun[]
		{
			var fixture = T()
			method.of(fixture)()
		}
	}
}

main: fun
{
	run[ScoreTests]()
}
```

```output
adds: true
startsEmpty: true
```

`method.of(value)` is always called right away. `value` must be something that can change, since some methods change it, unless `method.isMut` is known to be false: `if !method.isMut && method.type: fun[-> i32]` calls only methods that read, on a value behind an `imm` too. A type such as `fun[]` holds for functions that return something as well, and the result is discarded. Methods that take `own self` and operators aren't listed.

### Generic functions

Generic functions and methods are listed too. `function.isGeneric` tests for one, and `function.typeParameters` lists its type and value parameters, each with a `name`, `isValue`, and for a value parameter a `type`. A constraint test on a type parameter holds when its declared constraints guarantee it. Calling one takes written type arguments: `function.type[i32]` describes the function with those arguments, and a constraint test on it holds only when they meet the function's constraints and the call shape fits. Inside it, `function.value[i32](...)` and `method.of(value)[i32](...)` call that instance:

```celvi
~ mod example
~
~ use std.io.printLine
~
Test: rec

Suite: rec
{
	#Test
	sizes[T]: fun(self)
	{
		printLine("size of {typeOf(T).name} is {sizeOf(T)}")
	}
}

main: fun
{
	var suite = Suite()
	for method in typeOf(Suite).methods
	{
		if method is Test && method.type[i32]: fun[]
			method.of(suite)[i32]()

		if method is Test && method.type[f64]: fun[]
			method.of(suite)[f64]()
	}
}
```

```output
size of i32 is 4
size of f64 is 8
```

Without type arguments, a test on a generic function's type is false. Calling a listed function or method isn't possible in a constant function, as with other function values.

## Constants, properties and parameters

`typeOf(T).constants` lists a type's constants, and `constant.value` is the constant. `typeOf(T).properties` lists the properties that can be read: `property.of(value)` calls the getter, and where `property.isWritable` is known to hold, `property.of(value) = x` calls the setter. A function's or method's `parameters` lists its parameters, without the receiver. Each has a `name`, a `type` and attributes, and parameters take attributes written before them:

```celvi
~ mod example
~
~ use std.io.printLine
~
Range: rec
{
	low: i32
	high: i32
}

Unit: rec
{
	hp: i32

	maxHealth: const i32 = 50

	health: prop i32
	{
		get(self) => self.hp
		set(mut self, value) => self.hp = value
	}

	heal: fun(mut self, #Range(1, 10) amount: i32)
	{
		self.hp += amount
	}
}

copyProperties[T]: fun(target: ptr[T], source: imm[T])
{
	for property in typeOf(T).properties
	{
		if property.isWritable && property.type: copy
			property.of(*target) = property.of(*source)
	}
}

main: fun
{
	var a = Unit(1)
	copyProperties(@a, @Unit(8))
	printLine("{a.health}")
	for method in typeOf(Unit).methods
	{
		for parameter in method.parameters
		{
			if parameter is Range range
				printLine("{method.name}.{parameter.name} in {range.low}..{range.high}")
		}
	}
}
```

```output
8
heal.amount in 1..10
```

Static properties, setters without a getter and `own self` getters aren't listed.

## Modules

`modOf(module)` describes a module the way `typeOf` describes a type. Its lists hold the module's `functions`, `constants`, `variables` and `types`, and the `modules` nested in it. Functions, constants and variables at the top of a module take attributes, so a loop can find the ones marked for it:

```celvi group=modules file=main.ce
~ mod example
~
~ use std.io.printLine
~
Test: rec

main: fun
{
	for function in modOf(tests).functions
	{
		if function is Test && function.type: fun[]
		{
			printLine("running {function.name}")
			function.value()
		}
	}

	for inner in modOf(tests).modules
		printLine("{inner.name} has {inner.functions.length} functions")
}
```

```celvi group=modules file=tests.ce
mod tests

use example.Test
use std.io.printLine

#Test
addsNumbers: fun
{
	printLine("  {1 + 2}")
}

helper: fun -> i32 => 4

#Test
countsLetters: fun
{
	printLine("  {"four".byteLength}")
}
```

```celvi group=modules file=tests/strings.ce
mod tests.strings

joins: fun
{
}
```

```output
running addsNumbers
  3
running countsLetters
  4
tests.strings has 1 functions
```

A function can take a module as a generic argument, with the `mod` constraint, so a library can list the modules of the program that uses it: `run[M: mod]` loops over `modOf(M)`, and the program calls `run[tests]()`. [Module parameters](language/modof.md#module-parameters) has an example.

Items come in a fixed order: by project, libraries before the program, then by file path, then by their place in a file. Nested modules come in order of their names. `variable.value` is a module variable itself, and it can be changed where `variable.isWritable` is known to hold. A loop over `types` names each record and enum as a type, so `typeOf(T)` describes it and `run[T]()` passes it on. [`modOf`](language/modof.md) has the details.

## Generating declarations

A `for` or `if` among the members of a record, enum, trait or `impl` block writes out the members inside it: once for each item of a list, or once if a constant condition holds. A string in a member's name position gives the member its name, `field.type` is the field's type, and `field.of(value)` reaches the field:

```celvi
~ mod example
~
~ use std.io.printLine
~
Player: rec
{
	health: i32
	speed: f32

	for field in typeOf(Player).fields
		"get{field.name}": fun(self) -> field.type => field.of(self)
}

Changes: rec
{
	for field in typeOf(Player).fields
	{
		"{field.name}Changed": bool
		"old{field.name}": field.type
	}
}

main: fun
{
	val player = Player(7, 2.5)
	printLine("{player.gethealth()} {player.getspeed()}")

	var changes = Changes()
	changes.oldhealth = 4
	changes.healthChanged = true
	printLine("{changes.oldhealth} {changes.healthChanged} {changes.speedChanged}")
}
```

```output
7 2.5
4 true false
```

Each copy is checked like a member written out by hand, with `field` standing for one field. Lists of fields, cases, types and type arguments can generate members, and the loops and conditions can test attributes and constraints. An enum can generate cases the same way, for example one case for each type in a module that has an attribute:

```celvi group=generated-cases file=main.ce
~ mod example
~
~ use example.messages.[Message, Ping, Pong]
~ use std.io.printLine
~
Packet: enum
{
	for T in modOf(messages).types
		if T is Message
			"{typeOf(T).name}"(value: T)
}

describe: fun(packet: Packet) -> i32 => match packet
{
	Ping(val ping) => ping.id
	Pong(val pong) => pong.id + pong.delay
}

main: fun
{
	printLine("{describe(Packet.Ping(Ping(1)))} {describe(Packet.Pong(Pong(2, 3)))}")
}
```

```celvi group=generated-cases file=messages.ce
mod example.messages

Message: pub rec

#Message
Ping: pub rec
{
	id: i32
}

#Message
Pong: pub rec
{
	id: i32
	delay: i32
}
```

```output
1 5
```

The lists and conditions see only the declarations written in the code, so a generated member can't decide what else is generated.

An error that only some copies have says which items they're for, as in "In the copies for 'x' and 'z'". Warnings and hints about how the code is written, such as unreachable code or an unused variable, appear only when every copy has them: a test on the item makes a branch dead in some copies, and that's what the test is for. Warnings about what one copy does, such as a float pattern for a `f32` field, are shown for the copies that have them.

### Generated requirements

A `for` or `if` in a trait's `req` list adds a requirement for each item, on the next line or between braces. A visitor can require a `visit` for every statement type in a module, so adding a statement type without handling it is an error in every visitor:

```celvi group=generated-requirements file=main.ce
~ mod example
~
~ use example.syntax.[If, Return, Statement]
~ use std.io.printLine
~
Visit[N, R]: trait
{
	visit: fun(mut self, node: imm[N]) -> R
}

VisitsStatements[R]: trait req
	for T in modOf(syntax).types
		if T: Statement
			Visit[T, R]

StatementVisitor[R]: trait req VisitsStatements[R]
{
	dispatch: fun(mut self, node: dyn[Statement]) -> R
	{
		for T in modOf(syntax).types
		{
			if T: Statement && Self: Visit[T, R] && *node is T statement
				ret self.visit(@statement)
		}

		panic
	}
}

Printer: rec

Printer: impl StatementVisitor[str]
{
	visit: fun(mut self, node: imm[If]) -> str => "if"
	visit: fun(mut self, node: imm[Return]) -> str => "return"
}

main: fun
{
	var printer = Printer()
	val first = If()
	val second = Return()
	printLine("{printer.dispatch(@first)} {printer.dispatch(@second)}")
}
```

```celvi group=generated-requirements file=syntax.ce
mod example.syntax

Statement: pub trait

If: pub rec impl Statement

Return: pub rec impl Statement
```

```output
if return
```

Keeping the generated part in a trait of its own, like `VisitsStatements` here, keeps the main trait's `req` list short. Another `req` item can follow a generated one after a `+` at the end of its line.

### At the top of a module

A `for` or `if` between a module's declarations writes out whole functions, constants, variables, types and `impl` blocks. An `impl` for every marked type works like a derive, and testing the trait first skips types that already implement it:

```celvi group=generated-module file=main.ce
~ mod example
~
~ use example.units.[Archer, Knight, Named, Wall]
~ use std.io.printLine
~
Describe: trait
{
	describe: fun(self) -> str
}

for T in modOf(units).types
	if T is Named && !(T: Describe)
		T: impl Describe
		{
			describe: fun(self) -> str => typeOf(T).name
		}

for T in modOf(units).types
	if T is Named
		"{typeOf(T).name}Changes": rec
		{
			for field in typeOf(T).fields
				"{field.name}Changed": bool
		}

show[T: Describe]: fun(value: T) => printLine(value.describe())

main: fun
{
	show(Archer(3))
	show(Knight(4))
	show(Wall())

	var changes = KnightChanges()
	changes.healthChanged = true
	printLine("{changes.healthChanged}")
}
```

```celvi group=generated-module file=units.ce
mod example.units

use example.Describe

Named: pub rec

#Named
Archer: pub rec
{
	range: i32
}

#Named
Knight: pub rec
{
	health: i32
}

#Named
Wall: pub rec impl Describe
{
	describe: fun(self) -> str => "a wall"
}
```

```output
Archer
Knight
a wall
true
```

Imports, modules and `ext` blocks can't be generated. Like everywhere else, the lists see only written declarations, so `modOf(example).types` doesn't list `KnightChanges`.

## Private fields

A loop lists only the fields that can be read where it's written, and `fields.length` counts the same ones. A type's own members see its `pvt` fields, and so does a trait's default body looping over `Self`. Anywhere else, a loop sees the fields that code there could read by name. A generic function sees the same fields for every type it's given: those readable in its own module.

```celvi
~ mod example
~
~ use std.io.printLine
~
Player: rec
{
	health: i32
	cooldown: pvt f32

	listed: fun(self) -> usize => typeOf(Player).fields.length
}

count[T]: fun -> usize => typeOf(T).fields.length

main: fun
{
	printLine("{Player().listed()} {count[Player]()}")
}
```

```output
2 1
```

A declaration with an attribute is listed everywhere: any loop, in any module or project, can read, call and change it as if it were public, where the declaration itself allows it. That's how a library finds what a program marked for it, private or not:

```celvi group=private file=main.ce
~ mod example
~
~ use std.io.printLine
~
Save: rec

saved[T]: fun(value: imm[T])
{
	for field in typeOf(T).fields
	{
		if field is Save
			printLine("saving {field.name}")
		else
			printLine("skipping {field.name}")
	}
}

main: fun
{
	val player = game.Player.start()
	saved(@player)
}
```

```celvi group=private file=game.ce
mod game

use example.Save

Player: pub rec
{
	#Save
	health: pvt i32

	cooldown: pvt f32

	name: str

	start: fun -> Player => Player()
}
```

```output
saving health
skipping name
```

## Limits

- Unions have no fields to list, since nothing says which one holds a value.
- A field can't be moved out of a value unless its type is known to copy.
- An array's length can't come from a description, just as it can't come from `sizeOf(T)` in generic code.
- Only fields, records, enums, enum cases, the functions, parameters, properties and constants of records and enums, and the functions, parameters, constants and variables of modules take attributes.
- Only lists of fields, cases, types and type arguments can generate declarations.
