# `enum`

An enum is a type whose values come from a fixed list of cases, and a case can hold values of its own, its payload.

## Forms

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

## Rules

- Cases go one per line, or on one line separated by commas. An enum needs at least one case, "'Nothing' needs at least one case", and each name appears once: "Case 'north' is declared more than once in 'Direction'".
- Every case has an integer value. The first is 0 and each next one is one more than the case before; `= value` sets it, and later cases count on from there. A value is a constant integer expression that can use constants and earlier cases by their bare names: "The value of 'other' must be a constant", "The value of 'half' must be an integer". Two cases with the same value are two names for one case.
- An enum needs a case with the value 0, "'Rank' needs a case with the value 0", and that case is its default: a `var` declared without a value starts as it. If that case has a payload, the enum has no default.
- An enum is stored as its tag, the smallest integer type that holds every case value. `enum(Tag)` picks any integer type: "'f32' isn't an integer type". Every value must fit in it: "'past' is 256, which doesn't fit in 'u8'".
- A payload is written like a parameter list, and each value needs a name. A case with a payload is made by calling it with one argument per value: "'Shape.rect' holds 2 values: width, height". A case without one takes no parentheses: "'Shape.empty' holds no values". Cases that share a value must hold the same payload types, and a case can hold its own enum only through a pointer.
- A case is written `Name.case`. Where the expected type is already known, as in a typed declaration, an argument, a returned value, an assignment, an array element or a comparison with a value of the enum, the bare case name works. Elsewhere: "Cannot infer the type of 'red'".
- Values of an enum without payloads compare with `==` and `!=` only. An enum with payloads has no `==`; test its values with [`is`](is.md) or [`match`](match.md), which also take the payload apart.
- An enum without payloads converts to any integer type with `i32(x)`, giving its case value, and back with `Name(n)`. Neither is implicit. A constant that matches no case is an error, "'Code' has no case with the value 50", and a value that matches none at run time panics.
- An enum can declare methods, static functions, properties, static fields, constants, operators and conversions, but no fields, constructors or destructor: "Cannot declare fields in enums". A member can't share a name with a case.
- A plain enum copies. `own enum` makes its values move instead, and an enum whose payloads hold owning values must be one: "Cannot store owning values in enums that aren't 'own'".
- `ext enum` is a C enum: any value of its tag type is valid, named or not. Its tag is `i32` unless written `ext enum(Tag)`, converting an integer to it never fails, it needs no case with the value 0, and a `match` expression on it needs an `else` arm. It keeps its own name: "Cannot name 'ext' enums".
- `enum match T` declares a tagless enum, which sorts the values of `T` into cases; see [Tagless enums](../enums.md#tagless-enums).

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Status: enum(u8)
{
	ok
	retry = 10
	failed
}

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
	val status: Status = failed
	printf("%d %d %d\n", i32(status), i32(sizeOf(Status)), i32(status == Status(11)))

	val shapes = [Shape.circle(2.0), Shape.rect(3.0, 4.0), Shape.empty]
	for shape in shapes
		printf("%.1f %d\n", shape.area(), i32(shape is circle(_)))
}
```

```output
11 1 1
12.0 1
12.0 0
0.0 0
```

## See also

- [Enums](../enums.md) in the guide
- [`match`](match.md), [`is` and patterns](is.md), [`rec`](rec.md)
- [`ext enum`](../calling-c.md#ext-enum) in Calling C
