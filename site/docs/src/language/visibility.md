# Visibility

`pub`, `mod` and `pvt` decide where a declaration or a member can be used.

## Forms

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

## Rules

- The word goes after the colon, before what the declaration is: `helper: pvt fun`, `Point: pub rec`, `limit: mod const i32 = 4`.
- A top-level declaration is visible in its project when it has no word. `pvt` keeps it to its file, `mod` to its module, in all of the module's files, and `pub` also exports it to every project that references this one.
- Types, traits, functions, constants, module variables and `ext` declarations take a visibility. Local variables don't: "Cannot use 'pvt' on local variables".
- Using a declaration where it isn't visible says which level hides it: "'helper' is private to its file", "'game.tool' is private to its module", "'shapes.scale' is private to its project". A nested module is a different module, so `mod` doesn't reach into it or out of it.
- Only `pub` declarations cross to other projects. Members of a `pub` type go with it, except those restricted below.
- A member of a type is visible wherever its type is, unless it's `pvt`, which keeps it to the type's own members, or `mod`, which keeps it to the module: "'cents' is private to its type", "'bonus' is private to its module". Members can't be `pub`: "Cannot declare 'pub' members".
- A `pvt` constructor means only the type's own code can make values: "'new' is private to its type". A destructor can't be restricted: "Cannot declare 'pvt' destructors". Enum cases are always as visible as their enum.
- A trait member with a body can be `pvt`, which keeps it to the trait's own bodies: "'helper' is private to its trait". A member that implements a trait in an `impl` block is as visible as the trait.
- `pvt set` and `mod set` let a field be read wherever it's visible but written only in its type or its module: "'cents' is read-only outside its type", "'deposits' is read-only outside its module". Its address there is an `imm`. They also work on `var` static fields, but not on `val` fields, functions or properties, or outside types: "Cannot use 'pvt set' on functions".
- In a `prop`, one accessor can be `pvt` or `mod`, which makes the property read-only or write-only elsewhere: "'health' is read-only outside its type", "'level' is write-only outside its type". Restricting both is "Cannot restrict both accessors".
- A visibility block gives its word to every declaration in it. `pvt { }`, `mod { }` and `pub { }` work at the top level, and `pvt { }` and `mod { }` in a type's body. `pvt ext { }` is an `ext` block inside a `pvt` block, and `pvt ext name: fun(...)` declares one C function; `mod ext` and `pub ext` work the same way. Inside a plain `ext` block, each declaration can have its own word.
- A declaration in a block can't name a visibility of its own, and blocks can't be nested: "Cannot use 'pvt' in 'mod' blocks". A `mod` block can hold `pvt set` fields. Two words on one declaration are "Cannot combine 'pvt' and 'mod'".
- A declaration can't mention a type that is less visible than itself, in its parameters, result, fields, payloads or the type of a module variable, including types built from it such as `ptr[Node]`: "'Node' is less visible than 'take'".

## Example

```celvi group=wallet file=main.ce
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	var wallet = bank.Wallet.empty()
	wallet.deposit(250)
	wallet.deposit(100)
	printf("%lld %d\n", wallet.cents, wallet.deposits)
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

```celvi error group=hidden file=main.ce
~ mod example
~
main: fun
{
	var wallet = bank.Wallet.empty()
	wallet.cents = 5
	wallet.deposits = 1
	val fee = bank.fee(100)
}
```

```celvi group=hidden file=bank.ce
mod bank

Wallet: rec
{
	cents: pvt set i64
	deposits: mod set i32

	empty: fun -> Wallet => Wallet()
}

fee: pvt fun(cents: i64) -> i64 => cents / 50
```

```errors
'cents' is read-only outside its type
'deposits' is read-only outside its module
'bank.fee' is private to its file
```

## See also

- [Visibility](../modules.md#visibility) in the guide
- [Member visibility](../methods.md#visibility) and [read-only fields](../methods.md#read-only-fields) in the guide
- [Libraries](../modules.md#libraries)
- [`mod`](mod.md), [`use`](use.md), [`prop`, `get` and `set`](prop.md)
