# `new`

`new: op` declares a constructor, which builds a value of its type, or an explicit conversion out of its type.

## Forms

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

## Rules

- A constructor is a member named `new`, declared as `op` with a block body or an `=>` expression body. It's called with the type's name, as in `Vec2(3, 4)`. One without parameters is written `new: op`; `new: op()` gets the hint "Redundant '()'".
- A constructor can't return a value, "Constructors cannot return values", but a bare `ret` ends it early.
- A type can have any number of constructors, but no two that one call could reach: "'Meters.new' overloads cannot accept the same arguments".
- Records and unions declare constructors in their own body, and in an `impl` block in their own module that adds constraints. Enums, trait implementations and extension blocks can't: "Cannot declare constructors in enums", "Cannot declare constructors in trait impls", "Cannot declare constructors in extension blocks".
- Inside a constructor, `self` is the value being built. Its fields that have a default start zeroed, and every other field must be set on every path before the constructor ends: "Cannot leave fields uninitialized", with the note "'id' is uninitialized". Until then, `self` can't be used as a whole: "Cannot use partly initialized values".
- A constructor can assign `self` as a whole, as in `self = Range(0, high)`. When every field has a default and the record has a destructor, `self` starts as an all-zero value, which is destroyed when it's replaced.
- A record that declares no constructor gets two: `Name(...)` with one argument per field, and `Name()` with every field zeroed when the record has a legal default. A union gets `Name()` and `Name(value)`. An enum's values come from its cases instead.
- Declaring any constructor removes the built-in ones, for every instantiation of a generic type. `Name()` then exists only if it's declared, and a `var` declared without a value starts uninitialized.
- `new: op = default` declares `Name()` with every field zeroed, and gives the type its legal default back: a `var` declared without a value starts zeroed again, and the call is a constant. It works with a destructor too. It takes no parameters, "Cannot use 'default' on constructors with parameters", and every field must have a default: "Cannot use 'default' when fields have no default".
- A constructor with one parameter is also a conversion into the type, but only when written `Name(value)`.
- `new: op(self) -> Type` declares an explicit conversion out of the type, which runs only when written `Type(value)`. Used where a `Type` is expected without it: "Cannot convert type 'Fixed' to 'i32'". It takes only its receiver, "Cannot take parameters in 'new' operators with 'self'", which can be `self`, `mut self` or `own self` as for [`as`](as.md). Its target can't be the type itself, and a type can't declare both an `as` and a `new` conversion to one target.
- `T: new` and `T: new(Type)` accept types with a matching constructor, field-by-field constructor or `new` conversion; see [Constraints](constraints.md).

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Vec2: rec
{
	x: f32
	y: f32

	new: op = default

	new: op(x: f32, y: f32)
	{
		self.x = x
		self.y = y
	}

	new: op(length: f32)
	{
		self = Vec2(length, 0)
	}

	new: op(self) -> f64 => f64(self.x * self.x + self.y * self.y)
}

main: fun
{
	var zero: Vec2
	val a = Vec2(3, 4)
	val b = Vec2(2)
	printf("%.0f %.0f %.0f %.0f\n", zero.x, a.y, b.x, b.y)
	printf("%.0f\n", f64(a))
}
```

```output
0 4 2 0
25
```

## See also

- [Constructors](../records.md#constructors) in the guide
- [`rec`](rec.md), [`drop`](drop.md), [`as`](as.md), [Conversions](conversions.md)
- [`new` out of a type](../conversions.md#new-out-of-a-type), [Legal defaults](../records.md#legal-defaults)
