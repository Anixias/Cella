# `enum`

An enum is a type whose values come from a fixed list of cases. A case can hold values of its own, its payload.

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

	area: fun(self) -> f64 => match self
	{
		empty => 0.0
		circle(val r) => 3.0 * r * r
		rect(val w, val h) => w * h
	}
}

main: fun
{
	val shapes = [Shape.circle(2.0), Shape.rect(3.0, 4.0), Shape.empty]
	for shape in shapes
		printLine("{shape.area():f1} {shape is circle(_)}")
}
```

```output
12.0 true
12.0 false
0.0 false
```

## Syntax

```forms
Name: enum
{
	case
	case = value
	case(name: Type, name: Type)
	member declarations
}

Name: enum { case, case, case }

Name: enum(Tag) { ... }
Name: own enum { ... }
Name: ext enum { ... }
Name: ext enum(Tag) { ... }
Name[T]: enum { ... }
```

```forms
Name.case
Name.case(value, value)
case
```

## Cases

Cases go one per line, or on one line separated by commas. An enum needs at least one case, and each case name appears once.

Every case has an integer value. The first is 0, and each next one is one more than the case before. `= value` sets a case's value, and later cases count on from there. A value is a constant integer expression, which can use constants and earlier cases by their bare names. Two cases with the same value are two names for one case.

An enum needs a case with the value 0, and that case is its default. A `var` declared without a value starts as it. If that case has a payload, the enum has no default.

## Tags

An enum is stored as its tag, the smallest integer type that holds every case value. `enum(Tag)` picks any integer type, and every case value must fit in it.

```celvi
~ mod example
~
~ use std.io.printLine
~
Status: enum(u8)
{
	ok
	retry = 10
	failed
}

main: fun
{
	val status: Status = failed
	printLine("{i32(status)} {sizeOf(Status)} {status == Status(11)}")
}
```

```output
11 1 true
```

## Payloads

A payload is written like a parameter list, and each of its values needs a name. A case with a payload is made by calling it with one argument per value. A case without one takes no parentheses.

Cases that share a value must hold the same payload types. A case can hold its own enum only through a pointer.

## Using cases

A case is written `Name.case`. The bare case name works where the expected type is already known: in a typed declaration, an argument, a returned value, an assignment, an array element, or a comparison with a value of the enum.

Values of an enum without payloads compare with `==` and `!=` only. An enum with payloads has no `==`. Its values are tested with [`is`](is.md) or [`match`](match.md), which also take the payload apart.

An enum without payloads converts to any integer type, as in `i32(x)`, which gives its case value. `Name(n)` converts back. Neither conversion is implicit. A constant that matches no case is an error, and a value that matches no case at run time panics.

## Members and ownership

An enum can declare methods, static functions, properties, static fields, constants, operators, and conversions. It cannot declare fields, constructors, or a destructor. A member cannot share a name with a case.

A plain enum copies. The values of an `own enum` move instead. An enum whose payloads hold owning values must be `own`.

## `ext enum`

An `ext enum` is a C enum. Any value of its tag type is valid, named or not. Its tag is `i32` unless written `ext enum(Tag)`.

Converting an integer to an `ext enum` never fails. It needs no case with the value 0, and a `match` expression on it needs an `else` arm. It keeps its own name.

```celvi
~ mod example
~
~ use std.io.printLine
~
Result: ext enum
{
	success
	failure
}

describe: fun(result: Result) -> str => match result
{
	success => "success"
	failure => "failure"
	else => "unknown"
}

main: fun
{
	printLine("{describe(Result(1))} {describe(Result(7))} {i32(Result(7))}")
}
```

```output
failure unknown 7
```

## Tagless enums

`enum match T` declares a tagless enum, which sorts the values of `T` into cases, as [Tagless enums](../enums.md#tagless-enums) describes.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'Nothing' needs at least one case | An enum has no cases. |
| Case 'north' is declared more than once in 'Direction' | Two cases share a name. |
| The value of 'other' must be a constant | A case value is not a constant. |
| The value of 'half' must be an integer | A case value is not an integer. |
| 'Rank' needs a case with the value 0 | No case has the value 0. |
| 'f32' isn't an integer type | The tag in `enum(Tag)` is not an integer type. |
| 'past' is 256, which doesn't fit in 'u8' | A case value does not fit in the tag type. |
| 'Shape.rect' holds 2 values: width, height | A case is made with the wrong number of payload values. |
| 'Shape.empty' holds no values | A case without a payload is called with parentheses. |
| Cannot infer the type of 'red' | A bare case name is used where the expected type is not known. |
| 'Code' has no case with the value 50 | A constant converted to an enum matches no case. |
| Cannot declare fields in enums | An enum declares a field. |
| Cannot store owning values in enums that aren't 'own' | An enum that is not `own` has a payload that owns a value. |
| Cannot name 'ext' enums | An `ext enum` is given another name. |

## See also

- [Enums](../enums.md) in the guide
- [`match`](match.md), [`is` and patterns](is.md), [`rec`](rec.md)
- [`ext enum`](../calling-c.md#ext-enum) in Calling C
