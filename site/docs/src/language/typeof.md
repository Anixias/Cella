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
Type is Attribute binding
for name in typeOf(Type).fields statement
for name, index in typeOf(Type).fields statement
name.name
name.type
name.of(value)
name.of(value) is Trait binding
name.of(value) is Trait @binding
name.of(value) is const Trait binding
name.isWritable
name.type: constraints
Type: constraints
Type == Type
Type != Type
name is Attribute binding
match name { arms }
match name.of(value) { arms }
for name in typeOf(Type).cases statement
value is name
name.value
name.hasDefault
for name in name.fields statement
for Name in typeOf(Type).typeArguments statement
typeOf(Name).isValue
typeOf(Name).value
typeOf(Name).type
for name in typeOf(Type).functions statement
for name in typeOf(Type).methods statement
name.value(arguments)
name.of(value)(arguments)
name.isMut
for name in typeOf(Type).constants statement
for name in typeOf(Type).properties statement
for name in name.parameters statement
for name in name.typeParameters statement
name.isGeneric
name.type[arguments]
name.value[arguments](arguments)
name.of(value)[arguments](arguments)
name.of(value) = value
```

```forms
Name: rec
{
	for name in list
		member
	if condition
	{
		members
	}
	"text {name.name}": member
}

Name: trait req Trait +
	for Name in list
		if condition
			Trait[Name]

for Name in list
	if condition
		Name: impl Trait
		{
			members
		}
```

## Descriptions

`typeOf(T).name` is the type's name, with its generic arguments, as a constant string. `fields.length`, `cases.length` and `typeArguments.length` count the fields, cases and generic arguments, as a `usize`. In a generic function both are worked out for each compiled copy: `typeOf(T).name` is `"Box[i32]"` in the copy for `Box[i32]`. Both, and the names, indexes and values a loop gives, can initialize a `const`.

A description exists only while compiling. It can be read, but not stored in a variable, passed to a function or used when the program runs.

`==` and `!=` between two types, as in `T == Player`, are constant `bool`s that tell whether they're the same type. In a generic function they're worked out for each compiled copy.

Only records have fields and only enums have cases. Other types have none, and unions can't list their fields.

## Names

Hover and messages name these values by what they describe: `typeOf(Point)` is a `typeOf[Point]`, its fields list a `typeOf[Point].fields`, and one of its fields a `typeOf[Point].field`. Cases, type arguments, payload fields, functions and methods are a `typeOf[Color].case`, a `typeOf[Box[i32]].typeArgument`, a `typeOf[Shape].case.field`, a `typeOf[Point].function` and a `typeOf[Point].method`. Constants, properties and parameters are a `typeOf[Point].constant`, a `typeOf[Point].property` and a `typeOf[Point].parameter`. A field's type is named by its loop variable, `field.type`, so its description is a `typeOf[field.type]`. These names can't be written in code.

## Loops over fields

A `for` loop over `typeOf(T).fields` runs its body once per field, in declaration order. The loop variable stands for the field: `name.name` is its name, as a string, and `name.of(value)` is that field of `value`. An index variable counts from 0.

`break`, `cont`, `ret` and labels work as in other loops, and so do [constant functions](../constant-functions.md). The loop variable can't be stored or used in a lambda.

## Field values

The body of a loop over fields is checked once, for all the fields together, so a field's value has no members. `name.of(value) is Trait binding` tests whether the field's type implements `Trait`. When it does, `binding` is the field as a value of that trait; when it doesn't, the test is false. `@binding` gives a pointer that can change the field, when the field can be changed and `value` can. Wherever the test is known to have passed, by the rules for [`is` bindings](is.md#scope-of-bindings), the field of any value is known to implement the trait.

`is const Trait` holds only when the field's type has an `impl const Trait`, so its members can be called in a constant function.

`name.of` takes a value of the described type or a pointer to one. The field follows the rules of a field written by name.

`name.type` describes the field's type, as `typeOf` would.

## Changing fields

`name.of(value)` is read-only. `name.isWritable` is a constant `bool`, true when the field could be changed by name where the loop is written. In the type's own members, and in a trait's default body looping over `Self`, every field can be changed. Where the test is known to have passed, `name.of(value)` can be changed and given to `@`.

A field can't be moved out of a value, unless its type is known to copy.

## Testing constraints

`Type: constraints` is a constant `bool`, true when the type meets the [constraints](constraints.md). They're written as after a type parameter's `:`, on the same line. The left side is a type, such as `T`, `Self`, `Player` or `Box[T]`, or the description of an item's type, such as `name.type`, but not `typeOf(T)`. Where a test on `name.type` is known to have passed, the field's type meets the constraints: `name.of(value)` is copied under `copy`, and a trait's members can be called on it. Where a test on `T` is known to have passed, `T` meets them: every value of type `T`, including those declared before the test, and every `T` written there.

A record or enum among the constraints holds when the type is that record or enum, with matching arguments, and where it holds, the type is that record or enum. In the brackets of a test, of constraints, a trait on a field's value or an attribute, a name that doesn't name anything else declares a type parameter, as in a bound. It takes the type found in that position, can take constraints, as in `Box[V: copy]`, and exists only where the test is known to have passed. A name that already names a type tests for that type, and `_` matches any argument, type or value, without naming it.

## Loops over cases

A `for` loop over `typeOf(T).cases` runs its body once per case, in declaration order. `name.name` is the case's name.

`value is name` tests whether `value` is that case. Where the test is known to have passed, `value` is known to be the case, and a loop over `name.fields` lists its payload. Each payload field works like a record field: `field.of(value)` is that payload value of `value`. Reading the payload of a value that isn't known to be the case is an error.

`name.value` is the case as a value of the enum, with every payload value set to its default. `name.hasDefault` is a constant `bool`, true when every payload type has a default. `value` can be used where `hasDefault` is known to hold, and anywhere for an enum without payloads: a concrete one, or a type parameter with the `enum` constraint. A variable that starts as `name.value` is known to be the case until it's assigned again, given to `@` or passed to a `mut` parameter. Changing it inside a loop that reads its payload is an error.

## Loops over type arguments

A `for` loop over `typeOf(T).typeArguments` runs its body once per generic argument. Arrays list their element type and length, and pointers their target type. The loop variable is the argument, named like a type parameter, and `typeOf(Name)` describes it. `typeOf(Name).isValue` is a constant `bool`, true for a value argument. Where it's known to hold, `typeOf(Name).value` is the value, an integer that takes the type its context needs, as a literal does, and `typeOf(Name).type` describes the value parameter's type. Where it's known not to hold, `Name` can be used as a type, and elsewhere that's an error.

## Loops over functions and methods

A `for` loop over `typeOf(T).functions` runs its body once per static function, and one over `typeOf(T).methods` once per method, in declaration order. Functions that take `own self`, operators, constructors and destructors aren't listed, and neither is anything code at the loop couldn't call by name, unless it has an attribute. `name.name` is the function's name, and `name.type` describes its type without the receiver, as `typeOf` would.

The function's type is checked once for every function, so it can be called only where a constraint test such as `name.type: fun[i32 -> i32]` is known to have passed. Then `name.value` is the static function as a value of that type, and `name.of(value)(arguments)` calls the method on `value`. A function type without a result, such as `fun[]`, also holds for functions that return something, and the result is discarded. `name.of(value)` can only be called, never stored.

`name.isGeneric` is a constant `bool`, true for a generic function, and a loop over `name.typeParameters` runs once per type or value parameter, with `name`, `isValue`, and `type` for a value parameter. A constraint test on a generic function's own type is false. `name.type[arguments]` describes the function with those type arguments, and a constraint test on it holds only when they meet its constraints and the call fits; inside it, `name.value[arguments](...)` and `name.of(value)[arguments](...)` call that instance. Type arguments are always written. Calling a listed function isn't possible in a constant function.

`name.isMut` is a constant `bool`, true for a `mut self` method. `value` must be a place that can be changed, except where `name.isMut` is known to be false, by the same rules as other tests, as in the `else` of a test or after `if name.isMut cont`. There, `value` can be anything, a value behind an `imm` included.

## Constants, properties and parameters

A loop over `typeOf(T).constants` runs once per constant of the type, and `name.value` is that constant. A loop over `typeOf(T).properties` runs once per property that can be read, leaving out static properties and setters without a getter. `name.of(value)` calls the getter and is a value, not a place. Where `name.isWritable` is known to hold, `name.of(value) = x` calls the setter, and `value` must be a place that can be changed. A loop over `name.parameters` of a function or method runs once per parameter, without the receiver, and `length` counts them. Each item has a `name`, a `type` and attributes.

## Attributes

`name is Attribute binding` tests whether a field or case has an attribute of that type, and names its value, read-only. A generic attribute's arguments can declare names, as in `name is Cases[C] cases`, by the rules for constraint tests. `name is Attribute` only tests. `T is Attribute binding` and `name.type is Attribute binding` read the attributes of a type. [Attributes](attributes.md) covers how they're written.

## `match`

`match` takes a field, a case, a type description or a field's value. Its arms are attribute types, or traits for a field's value, and are tested in order: the first one that holds runs. A `match` expression needs an `else`. Bindings, `@` and guards work as with `is`.

## Generated declarations

A `for` or `if` among the members of a record, enum, trait or `impl` block, in a trait's `req` list, or between a module's declarations, writes out what it holds once for each item, or once if its constant condition holds. Its list must be fields, cases, types or type arguments. A string in a member's or case's name position names it, and `field.type` is the field's type wherever a type goes. Each copy is checked like written code. An error in only some copies names their items. Warnings and hints about how the code is written appear only when every copy has them; warnings about what a copy does appear for the copies that have them. The lists and conditions see only the declarations written in the code. [Generating declarations](../type-metadata.md#generating-declarations) has examples.

## Private fields

A loop lists only the fields readable where it's written, and `length` counts the same ones. `pvt` fields are listed in the type's own members and in a trait's default body looping over `Self`, and `mod` fields in the type's module. A loop over a type parameter's fields lists the fields readable in its own module, whatever the type. A field, function, property or constant with an attribute is listed everywhere, and can be read, called and changed through metadata as if it were public.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use 'typeOf[Point]' at run time | A description is stored, passed on or used as a value. |
| Cannot use 'typeOf[Point].field' at run time | A loop variable is stored, passed on or used as a value. |
| Cannot list the fields of unions | `fields` is used on a union. |
| Cannot use 'value' outside a test of 'hasDefault' | `value` is used on a case that might have a payload without a default. |
| 'Point' isn't an enum | `value` is used on a case of a type that isn't an enum. |
| 'value' might not be 'case' | A payload is read from a value not known to be the case. |
| Cannot change 'result' in a loop that reads its payload | A variable known to be a case is changed in a loop that reads its payload. |
| Cannot use 'field' in lambdas | A lambda uses a loop variable or a value whose type is a field's type. |
| Cannot change 'field.of(*target)' | A field is changed or given to `@` outside a test of `isWritable`. |
| Cannot change 'fixture' | `name.of(value)` is called on a value that can't be changed, where `isMut` isn't known to be false. |
| Cannot use 'typeOf(A).value' outside a test of 'isValue' | `value` or `type` of a type argument is used where it might be a type. |
| Cannot use 'A' as a type outside a test of 'isValue' | A type argument is used as a type where it might be a value. |
| Cannot call a value of type 'function.type[i32]' | An instance of a generic function is called outside a constraint test on it. |
| Cannot use 'method.of' outside a call | `name.of(value)` of a method or property is used without a value. |
| Cannot change 'property.of(*target)' | A property is written outside a test of `isWritable`. |
| Cannot call a value of type 'function.type' | A function from a loop is called outside a constraint test on its type. |
| Cannot move values out of 'T' | A field whose type isn't known to copy is moved out of a value. |
| This match doesn't handle every value of 'typeOf[Point].field' | A `match` expression on a description has no `else`. |
| 'value' isn't a type description | The left side of a constraint test isn't a type or a description of one. |
| Cannot test 'typeOf(T)' | A test, `match` or comparison is written on `typeOf(T)` instead of on `T`. |
| Cannot test 'trait' | A constraint test uses `trait`. |
| Expected a constraint | Nothing follows a constraint test's `:` on its line. |
| Cannot use 'const' in this pattern | `const` is used in a pattern other than a trait test on a field's value. |
| Cannot convert type 'Other' to 'Point' | `of` is given a value of another type. |
| Cannot change attributes | An attribute test uses `@`. |
| Expected a type | A test on a field names something other than a type, or takes it apart with parentheses. |
| Cannot generate declarations from functions | A generated declaration's list isn't fields, cases, types or type arguments. |
| Cannot generate requirements from type 'integer literal' | A generated requirement's list isn't a list of items. |
| 'a-x' is not a valid name | A computed name isn't a name. |
| Expected a trait | A generated requirement is something other than a trait. |
| Cannot generate imports | A `use` is inside a generated declaration. |
| Cannot generate 'ext' blocks | An `ext` block is inside a generated declaration. |

## See also

- [Type metadata](../type-metadata.md) in the guide
- [Attributes](attributes.md), [`for`](for.md), [`is` and patterns](is.md), [Visibility](visibility.md)
