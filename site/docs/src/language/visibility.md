# Visibility

`pub`, `mod`, and `pvt` decide where a declaration or a member can be used.

```celvi
~ mod example
~
~ use std.io.printLine
~
Point: pub rec { x: i32, y: i32 }

limit: mod const i32 = 4

clamp: pvt fun(value: i32) -> i32
{
	if value > limit
		ret limit

	ret value
}

main: fun
{
	val point = Point(clamp(9), clamp(2))
	printLine("{point.x} {point.y}")
}
```

```output
4 2
```

## Syntax

```forms
name: pub declaration
name: mod declaration
name: pvt declaration
```

```forms
field: pvt set Type
field: mod set Type
```

```forms
pvt
{
	declarations
}

pvt ext
{
	declarations
}

pvt ext name: fun(parameters) -> Type
```

## Levels

The word goes after the colon, before what the declaration is, and a declaration has at most one. It sets where a top-level declaration is visible.

| Word | Visible in |
| --- | --- |
| none | its project |
| `pvt` | its file |
| `mod` | its module, in all of the module's files |
| `pub` | its project and every project that references it |

Types, traits, functions, constants, module variables, and `ext` declarations take a visibility. Local variables do not.

Using a declaration where it is not visible is an error that names the level that hides it. A nested module is a different module, so `mod` does not reach into it or out of it.

The members of a `pub` type go with it to other projects, except `pvt` and `mod` members.

## Members

A member of a type is visible wherever its type is. `pvt` keeps it to the type's own members, and `mod` keeps it to the module. Members cannot be `pub`.

A `pvt` constructor means only the type's own code can make values. A destructor cannot be restricted. Enum cases are always as visible as their enum.

A trait member with a body can be `pvt`, which keeps it to the trait's own bodies. A member that implements a trait in an `impl` block is as visible as the trait.

## Read-only fields

`pvt set` and `mod set` let a field be read wherever it is visible, but written only in its type or its module. Elsewhere, its address is an `imm`. They also work on `var` static fields, but not on `val` fields, functions, properties, or anything outside a type.

```celvi group=wallet file=main.ce
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var wallet = bank.Wallet.empty()
	wallet.deposit(250)
	wallet.deposit(100)
	printLine("{wallet.cents} {wallet.deposits}")
}
```

```celvi group=wallet file=bank.ce
mod bank

Wallet: pub rec
{
	cents: pvt set i64
	deposits: mod set i32

	new: pvt op(cents: i64)
	{
		self.cents = cents
	}

	empty: fun -> Wallet => Wallet(0)

	deposit: fun(mut self, cents: i64)
	{
		self.cents += cents - fee(cents)
		count(@self)
	}
}

pvt
{
	fee: fun(cents: i64) -> i64 => cents / 50
	count: fun(wallet: ptr[Wallet]) => wallet.deposits += 1
}
```

```output
343 2
```

In a `prop`, one accessor can be `pvt` or `mod`, which makes the property read-only or write-only elsewhere. Restricting both accessors is an error.

## Visibility blocks

A visibility block gives its word to every declaration in it. `pvt { }`, `mod { }`, and `pub { }` work at the top level, and `pvt { }` and `mod { }` work in a type's body.

`pvt ext { }` is an `ext` block inside a `pvt` block, and `pvt ext name: fun(...)` declares a single `ext` function. `mod ext` and `pub ext` work the same way. Inside a plain `ext` block, each declaration can have its own word.

A declaration in a block cannot name a visibility of its own, and blocks cannot be nested. A `mod` block can hold `pvt set` fields.

## Less visible types

A declaration cannot mention a type that is less visible than itself. That covers its parameters, its result, its fields, its payloads, and the type of a module variable, including types built from the type, such as `ptr[Node]`.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use 'pvt' on local variables | A local variable has a visibility. |
| 'helper' is private to its file | A `pvt` declaration is used in another file. |
| 'game.tool' is private to its module | A `mod` declaration is used in another module. |
| 'shapes.scale' is private to its project | A declaration without a word is used in another project. |
| 'cents' is private to its type | A `pvt` member is used outside its type. |
| 'bonus' is private to its module | A `mod` member is used outside its module. |
| Cannot declare 'pub' members | A member is `pub`. |
| 'new' is private to its type | A `pvt` constructor is used outside its type. |
| Cannot declare 'pvt' destructors | A destructor is restricted. |
| 'helper' is private to its trait | A `pvt` trait member is used outside the trait's own bodies. |
| 'cents' is read-only outside its type | A `pvt set` field is written outside its type. |
| 'deposits' is read-only outside its module | A `mod set` field is written outside its module. |
| Cannot use 'pvt set' on functions | `pvt set` or `mod set` is on a `val` field, a function, a property, or a declaration outside a type. |
| 'health' is read-only outside its type | A property whose `set` is `pvt` is written outside its type. |
| 'level' is write-only outside its type | A property whose `get` is `pvt` is read outside its type. |
| Cannot restrict both accessors | Both accessors of a property are restricted. |
| Cannot use 'pvt' in 'mod' blocks | A declaration in a block names a visibility, or a block is nested in another. |
| Cannot combine 'pvt' and 'mod' | A declaration has two visibility words. |
| 'Node' is less visible than 'take' | A declaration mentions a type that is less visible than itself. |

## See also

- [Visibility](../modules.md#visibility) in the guide
- [Member visibility](../methods.md#visibility) and [read-only fields](../methods.md#read-only-fields) in the guide
- [Libraries](../modules.md#libraries)
- [`mod`](mod.md), [`use`](use.md), [`prop`, `get` and `set`](prop.md)
