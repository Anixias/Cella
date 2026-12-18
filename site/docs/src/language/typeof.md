# `typeOf`

`typeOf` describes a type while compiling: its name, its fields, its cases, its generic arguments and their attributes.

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
typeOf(Type).cases
typeOf(Type).typeArguments
typeOf(Type).fields.length
typeOf(Type) is Attribute binding
for name in typeOf(Type).fields statement
for name, index in typeOf(Type).fields statement
name.name
name.type
name.of(value)
name.of(value) is Trait binding
name.of(value) is Trait @binding
name.isWritable
name is Attribute binding
for name in typeOf(Type).cases statement
name.value
for name in typeOf(Type).typeArguments statement
```

## Descriptions

`typeOf(T).name` is the type's name, with its generic arguments, as a constant string. `fields.length`, `cases.length` and `typeArguments.length` count the fields, cases and generic arguments, as a `usize`. In a generic function both are worked out for each compiled copy: `typeOf(T).name` is `"Box[i32]"` in the copy for `Box[i32]`.

A description exists only while compiling. It can be read, but not stored in a variable, passed to a function or used when the program runs.

Only records have fields and only enums have cases. Other types have none, and unions can't list their fields.

## Loops over fields

A `for` loop over `typeOf(T).fields` runs its body once per field, in declaration order. The loop variable stands for the field: `name.name` is its name, as a string, and `name.of(value)` is that field of `value`. An index variable counts from 0.

`break`, `cont`, `ret` and labels work as in other loops. A loop over fields can't be used in a constant function, and its variable can't be stored, used in a lambda or given to `match`.

## Field values

The body of a loop over fields is checked once, for all the fields together, so a field's value has no members. `name.of(value) is Trait binding` tests whether the field's type implements `Trait`. When it does, `binding` is the field as a value of that trait; when it doesn't, the test is false. `@binding` gives a pointer that can change the field, when the field can be changed and `value` can. For the rest of the `if`, and of an `&&` that follows the test, the field of any value is known to implement the trait.

`name.of` takes a value of the described type or a pointer to one. The field follows the rules of a field written by name.

`name.type` describes the field's type, as `typeOf` would.

## Changing fields

`name.of(value)` is read-only. `name.isWritable` is a constant `bool`, true when the field could be changed by name where the loop is written. In the type's own members, and in a trait's default body looping over `Self`, every field can be changed. For the rest of an `if` that tests `name.isWritable`, and of an `&&` that follows the test, `name.of(value)` can be changed, moved out of and given to `@`.

## Loops over cases

A `for` loop over `typeOf(T).cases` runs its body once per case, in declaration order. `name.name` is the case's name, and `name.value` is the case as a value of the enum. `value` needs an enum without payloads: a concrete one, or a type parameter with the `enum` constraint.

## Loops over type arguments

A `for` loop over `typeOf(T).typeArguments` runs its body once per generic argument. The loop variable describes the argument as `typeOf` would. Its fields can't be listed.

## Attributes

`name is Attribute binding` tests whether a field or case has an attribute of that type, and names its value, read-only. `name is Attribute` only tests. `typeOf(T) is Attribute binding`, `name.type is Attribute binding` and the same test on a type argument read the attributes of a type. [Attributes](attributes.md) covers how they're written.

## Private fields

A loop lists only the fields readable where it's written, and `length` counts the same ones. `pvt` fields are listed in the type's own members and in a trait's default body looping over `Self`, and `mod` fields in the type's module. A loop over a type parameter's fields lists the fields readable in its own module, whatever the type.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use 'typeOf(Point)' at run time | A description is stored, passed on or used as a value. |
| Cannot use 'typeOf(Point).fields[i]' at run time | A loop variable is stored, passed on or used as a value. |
| Cannot list the fields of unions | `fields` is used on a union. |
| 'Shape' has payloads | `value` is used on a case of an enum with payloads. |
| 'value' requires 'T: enum' | `value` is used on a case of a type parameter without the `enum` constraint. |
| 'Point' isn't an enum | `value` is used on a case of a type that isn't an enum. |
| Cannot loop over fields in constant functions | A loop over fields is in a constant function. |
| Cannot use 'field' in lambdas | A lambda uses a loop variable or a value whose type is a field's type. |
| Cannot use 'match' on 'typeOf(Point).fields[i]' | A loop variable is given to `match`. |
| Cannot change 'field.of(*target)' | A field is changed, moved out of or given to `@` outside a test of `isWritable`. |
| Cannot convert type 'Other' to 'Point' | `of` is given a value of another type. |
| Cannot change attributes | An attribute test uses `@`. |
| Expected a type | A test on a field names something other than a type, or takes it apart with parentheses. |

## See also

- [Type metadata](../type-metadata.md) in the guide
- [Attributes](attributes.md), [`for`](for.md), [`is` and patterns](is.md), [Visibility](visibility.md)
