# Keywords

Keywords are words with a meaning of their own. Reserved keywords can never be names, and contextual keywords are names wherever the grammar does not expect them.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val set = 3
	val copy = set * 2
	printLine("{set} {copy}")
}
```

```output
3 6
```

## Reserved keywords

```forms
alignOf  atomic   break    const    cont     default  defer    do
drop     dyn      else     false    for      fun      if       in
is       loop     match    modOf    mut      nameOf   new      null
own      panic    ret      self     sizeOf   true     typeOf   undef
use      val      var      when     while
```

A reserved keyword cannot name a variable, parameter, function, type, field, or case. Keywords are case-sensitive, so `Match` is an ordinary name.

## Contextual keywords

```forms
as       copy     enum     ext      get      impl     mod      op
prop     pub      pvt      rec      req      set      trait    union
weak
```

A contextual keyword has its meaning only where the grammar expects it, such as at the start of a declaration or after a declaration's colon. Anywhere else it is an ordinary name.

## Memory orderings

```forms
relaxed  acquire  release  acquire release
```

The memory orderings are keywords only right after `atomic`.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var counter = 0
	atomic relaxed *@counter += 6
	val release = atomic acquire *@counter
	printLine("{release}")
}
```

```output
6
```

## Meanings

| Keyword | Meaning |
| --- | --- |
| [`acquire`, `relaxed`, `release`](atomic.md) | Choose an atomic operation's memory ordering. |
| [`alignOf`](sizeof.md) | The alignment of a type or value in bytes, as a `usize`. |
| [`as`](as.md) | Declares an implicit conversion, `as: op(self) -> T`. |
| [`atomic`](atomic.md) | Starts an atomic load, store, update, or fence. `T: atomic` constrains a type parameter. |
| [`break`](break.md) | Leaves a loop. |
| [`const`](const.md) | Declares a compile-time constant. Also marks [constant functions](../constant-functions.md), accessors, implementations, value parameters, and constant bounds. |
| [`cont`](break.md) | Starts a loop's next pass. |
| [`copy`](constraints.md) | `T: copy` constrains a type parameter to types that can be copied. |
| [`default`](new.md) | Restores zeroed construction, `new: op = default`. `T: default` constrains a type parameter. |
| [`defer`](defer.md) | Puts a statement off until its block ends. |
| [`do`](while.md) | Runs a loop's body once before its condition is first checked. |
| [`drop`](drop.md) | Names destructors, `drop: op`, and destroys a value through a pointer, `drop *p`. `T: drop` constrains a type parameter. |
| [`dyn`](dyn.md) | Names trait object types, as in `dyn[Shape]` and `dyn[mut Shape]`. |
| [`else`](if.md) | Runs a statement when an `if` condition is false. As a `match` arm, it matches every other value. |
| [`enum`](enum.md) | Declares an enum. `T: enum` and `T: enum(Tag)` constrain a type parameter. |
| [`ext`](ext.md) | Declares C functions and globals, C function types, C-compatible enums, and C names. `T: ext` constrains a type parameter. |
| [`false`](bool.md) | One of the two `bool` values. |
| [`for`](for.md) | Runs a statement for each element. `for: op` declares a loop operator. |
| [`fun`](fun.md) | Declares functions, starts lambdas, and names function types. |
| [`get`](prop.md) | Declares a property's reader. |
| [`if`](if.md) | Runs a statement when a condition is true. |
| [`impl`](impl.md) | Implements traits for a type, as in `Circle: impl Shape`, and adds members in `impl` blocks. |
| [`in`](for.md) | Separates a `for` loop's variable from what it walks. `in: op` declares a loop operator. |
| [`is`](is.md) | Tests a value against a pattern, as in `shape is circle(_)`. |
| [`loop`](loop.md) | Repeats a statement until a jump leaves it. |
| [`match`](match.md) | Picks an arm by matching a value against patterns. |
| [`mod`](mod.md) | Starts a file's `mod` line, keeps a declaration within its module, and starts a path at the root module. `M: mod` makes a parameter that takes a module. |
| [`modOf`](modof.md) | Describes a module while compiling: its name and its declarations. |
| [`mut`](../methods.md#receivers) | Marks a receiver that can be changed, the left side of a compound assignment operator, and a [trait object](dyn.md) that can change its value. |
| [`nameOf`](sizeof.md) | The name of a declaration as a string, as in `nameOf(Point)`. |
| [`new`](new.md) | Names constructors and explicit [conversions](conversions.md). `T: new(...)` constrains a type parameter. |
| [`null`](ptr.md) | The null pointer. `T: null` constrains a type parameter. |
| [`op`](op.md) | Declares operators, constructors, destructors, and conversions. |
| [`own`](own.md) | Declares types whose values only move, marks a receiver that [takes the value](../methods.md#consuming-the-value), and moves a value out of a place. |
| [`panic`](panic.md) | Stops the program with a message. `panic: op` declares a module's panic operator. |
| [`prop`](prop.md) | Declares a property. |
| [`pub`](visibility.md) | Exports a declaration from its project. |
| [`pvt`](visibility.md) | Keeps a declaration within its file, or a member within its type. |
| [`rec`](rec.md) | Declares a record. |
| [`req`](rec.md) | Marks fields that every construction must set, and lists what a [trait](trait.md) requires. |
| [`ret`](ret.md) | Returns from a function, with or without a value. |
| [`self`](../methods.md) | The value a method was called on. |
| [`set`](prop.md) | Declares a property's writer. `pvt set` and `mod set` limit who can write a field. |
| [`sizeOf`](sizeof.md) | The size of a type or value in bytes, as a `usize`. |
| [`trait`](trait.md) | Declares a trait. `K: trait` makes a parameter that takes a trait. |
| [`true`](bool.md) | One of the two `bool` values. |
| [`typeOf`](typeof.md) | Describes a type while compiling: its name and its fields. |
| [`undef`](undef.md) | A value left uninitialized on purpose. |
| [`union`](union.md) | Declares a union. |
| [`use`](use.md) | Imports names from other modules. `use when` keeps a file only in some builds, and `@use` shares a [documentation comment](documentation-comments.md). |
| [`val`](val.md) | Declares a binding that cannot be reassigned. |
| [`var`](val.md) | Declares a binding that can be reassigned. |
| [`weak`](ext.md) | Marks an `ext` function as a fallback that a definition elsewhere in the program replaces. |
| [`when`](when.md) | Keeps code only when a flag condition holds. |
| [`while`](while.md) | Repeats a statement while a condition is true. |

## Built-in names

```forms
i8       i16      i32      i64      i128     isize
u8       u16      u32      u64      u128     usize
f32      f64      bool     char     str      cstr
ptr      imm      array    fstr     never    Self
```

The built-in names are not keywords, but nothing can be declared with them.

| Name | Meaning |
| --- | --- |
| [`i8`, `i16`, `i32`, `i64`, `i128`, `isize`](integers.md) | Signed integers, from 8 to 128 bits wide or as wide as a pointer. |
| [`u8`, `u16`, `u32`, `u64`, `u128`, `usize`](integers.md) | Unsigned integers, from 8 to 128 bits wide or as wide as a pointer. |
| [`f32`, `f64`](floats.md) | Single and double precision floating-point numbers. |
| [`bool`](bool.md) | `true` or `false`. |
| [`char`](char.md) | One Unicode character, stored as its code point. |
| [`str`, `cstr`](str.md) | A read-only view of UTF-8 text, and a pointer to zero-terminated text. |
| [`ptr`](ptr.md) | Pointer types that can read and write, `ptr[T]` and plain `ptr`. |
| [`imm`](ptr.md) | Read-only pointer types, `imm[T]` and plain `imm`. |
| [`array`](array.md) | Fixed-length arrays, `array[T, length]`. |
| [`fstr`](fstr.md) | String templates, `fstr[Trait]`. |
| [`never`](never.md) | The result type of a function that never returns. |
| [`Self`](trait.md) | The implementing type, inside a trait. |

## Diagnostics

| Message | Cause |
| --- | --- |
| 'match' is a keyword | A reserved keyword names a variable, parameter, function, type, field, or case. |
| Cannot use 'str' as a name | A built-in name is declared. |

## See also

- [Keywords](../lexical-structure.md#keywords) in the guide
- [Names](names.md)
