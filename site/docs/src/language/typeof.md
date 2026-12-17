# `typeOf`

`typeOf` describes a type while compiling: its name, its fields and their attributes.

```celvi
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
	printLine("{typeOf(Point).name}: {typeOf(Point).fields.length} fields")
	for field in typeOf(Point).fields
		printLine(field.name)
}
```

```output
Point: 2 fields
x
y
```

## Syntax

```forms
typeOf(Type)
typeOf(Type).name
typeOf(Type).fields
typeOf(Type).fields.length
for name in typeOf(Type).fields statement
for name, index in typeOf(Type).fields statement
name.name
name.of(value)
name.of(value) is Trait binding
name.of(value) is Trait @binding
name is Attribute binding
```

## Descriptions

`typeOf(T).name` is the type's name, with its generic arguments, as a constant string. `typeOf(T).fields.length` is the number of fields, as a `usize`. In a generic function both are worked out for each compiled copy: `typeOf(T).name` is `"Box[i32]"` in the copy for `Box[i32]`.

A description exists only while compiling. It can be read, but not stored in a variable, passed to a function or used when the program runs.

Only records have fields. Other types have none, and unions can't list theirs.

## Loops over fields

A `for` loop over `typeOf(T).fields` runs its body once per field, in declaration order. The loop variable stands for the field: `name.name` is its name, as a string, and `name.of(value)` is that field of `value`. An index variable counts from 0.

`break`, `cont`, `ret` and labels work as in other loops. A loop over fields can't be used in a constant function, and its variable can't be stored, used in a lambda or given to `match`.

## Field values

The body of a loop over fields is checked once, for all the fields together, so a field's value has no members. `name.of(value) is Trait binding` tests whether the field's type implements `Trait`. When it does, `binding` is the field as a value of that trait; when it doesn't, the test is false. `@binding` gives a pointer that can change the field, when `value` can change. For the rest of the `if`, and of an `&&` that follows the test, the field of any value is known to implement the trait.

`name.of` takes a value of the described type or a pointer to one. The field follows the rules of a field written by name.

## Attributes

`name is Attribute binding` tests whether the field has an attribute of that type, and names its value, read-only. `name is Attribute` only tests. [Attributes](attributes.md) covers how they're written.

## Private fields

A loop lists `pvt` fields only in the type's own members, and in a trait's default body looping over `Self`. Anywhere else, listing the fields of a type with `pvt` fields is an error. For a type parameter, the error is at each call with a type that has them.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use 'typeOf(Point)' at run time | A description is stored, passed on or used as a value. |
| Cannot use 'typeOf(Point).fields[i]' at run time | A loop variable is stored, passed on or used as a value. |
| Cannot list the fields of unions | `fields` is used on a union. |
| Cannot list the fields of 'Player' | The type has `pvt` fields that can't be read where the loop is, or where the generic function is called. |
| Cannot loop over fields in constant functions | A loop over fields is in a constant function. |
| Cannot use 'field' in lambdas | A lambda uses a loop variable or a value whose type is a field's type. |
| Cannot use 'match' on 'typeOf(Point).fields[i]' | A loop variable is given to `match`. |
| Cannot convert type 'Other' to 'Point' | `of` is given a value of another type. |
| Cannot change attributes | An attribute test uses `@`. |
| Expected a type | A test on a field names something other than a type, or takes it apart with parentheses. |

## See also

- [Type metadata](../type-metadata.md) in the guide
- [Attributes](attributes.md), [`for`](for.md), [`is` and patterns](is.md), [Visibility](visibility.md)
