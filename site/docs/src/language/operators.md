# Operators and precedence

Operators combine values into expressions. This page lists every operator and symbol, how tightly each binds, and which ones a type can declare.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val flags = 0b0110
	val mask = 0b0100
	val total = 2 + 3 * 4
	printLine("{total} {flags & mask == mask} {1 + 2 << 1}")
}
```

```output
14 true 6
```

## Syntax

```forms
left operator right
operator operand
operand?
value is pattern
place = value
place operator= value
```

## Precedence

An operator on a higher row binds tighter than one on a lower row.

| Level | Operators | Grouping |
| --- | --- | --- |
| 1 | Postfix `.`, `()`, `[]`, `?` | left to right |
| 2 | Prefix `-`, `+`, `!`, `~`, `*`, `@`, `own`, `atomic` | right to left |
| 3 | `*`, `/`, `%`, `*%` | left to right |
| 4 | `+`, `-`, `+%`, `-%` | left to right |
| 5 | `<<`, `>>`, `<<<`, `>>>` | left to right |
| 6 | `&` | left to right |
| 7 | `^` | left to right |
| 8 | `\|` | left to right |
| 9 | `<`, `<=`, `>`, `>=` | chained |
| 10 | `is` | does not chain |
| 11 | `==`, `!=` | chained |
| 12 | `&&` | left to right |
| 13 | `\|\|` | left to right |
| 14 | `=` and the compound assignments | right to left |

Unlike C, `&`, `^`, and `|` bind tighter than comparisons, so a mask test needs no parentheses. `flags & mask == mask` is `(flags & mask) == mask`, and `1 | 2 == 3` is `(1 | 2) == 3`. As in C, shifts bind looser than `+` and `-`, so `1 + 2 << 1` is 6.

Postfix operators bind tighter than prefix ones. `*p.next` is `*(p.next)`, `@values[i]` is `@(values[i])`, and `-parse(a)?` is `-(parse(a)?)`.

Prefix operators group right to left, postfix and binary ones left to right, and assignments right to left, so `a = b = 5` stores 5 in `b` and then in `a`.

## Chained comparisons

A run of `<`, `<=`, `>`, and `>=` is one chained comparison. `a < b <= c` means `a < b && b <= c`, with `b` evaluated once. `==` and `!=` chain the same way among themselves, so `a == b == c` compares three values.

A chain stops at the first comparison that is false, and the operands after it do not run.

```celvi
~ mod example
~
~ use std.io.print
~ use std.io.printLine
~
trace: fun(value: i32) -> i32
{
	print("[{value}]")
	ret value
}

main: fun
{
	printLine(" {1 < trace(5) <= 10}")
	printLine(" {trace(3) < trace(2) < trace(1)}")
	printLine("{2 == 2 != 3}")
}
```

```output
[5] true
[3][2] false
true
```

## `is`

`is` sits between the comparisons and `==`. Its left side can be arithmetic or a comparison, and its result can be compared with `==`. It does not chain, so `x is 1 is true` is an error.

```celvi
~ mod example
~
~ use std.io.printLine
~
Shape: enum
{
	circle(radius: f64)
	square(side: f64)
}

main: fun
{
	val a = Shape.circle(1)
	val b = Shape.square(2)
	val count = 6
	printLine("{count + 1 is 7} {a is circle(_) == b is circle(_)}")
}
```

```output
true false
```

## Evaluation order

Operands run from left to right, whatever the precedence. `&&` and `||` run their right side only when it is needed. `&`, `|`, and `^` on `bool` always run both sides.

## Line breaks

A new line ends an expression, so a line cannot start with a binary operator, an assignment, `is`, `&&`, `||`, or `=>`. A long expression breaks after an operator instead.

`-`, `+`, `*`, `!`, `~`, and `@` can start a line, but there they are prefix operators that start a new statement. [Lines and separators](lines.md) has the full rules.

```celvi error
~ mod example
~
ready: fun(a: bool, b: bool) -> bool
{
	val both = a
		&& b
	ret both
}
~
~ main: fun
~ {
~ }
```

```errors
Cannot start a line with '&&'
```

## Operators

| Operator | Meaning | Declared as |
| --- | --- | --- |
| [`a + b`, `a - b`, `a * b`, `a / b`, `a % b`](integers.md) | Addition, subtraction, multiplication, division, and remainder. | `+: op(a: T, b: T)` |
| [`a +% b`, `a -% b`, `a *% b`](integers.md) | Addition, subtraction, and multiplication that wrap around in every build. | `+%: op(a: T, b: T)` |
| `-a`, `+a` | Negation, and the value unchanged. | `-: op(self)` |
| [`a & b`, `a \| b`, `a ^ b`](integers.md) | Bitwise and, or, and exclusive or. On `bool`, and and or without short-circuiting, and true when the two differ. | `&: op(a: T, b: T)` |
| `~a` | Bitwise not. | `~: op(self)` |
| `a << b`, `a >> b` | Shifts. A right shift of a signed value keeps the sign bit. | `<<: op(a: T, b: U)` |
| `a <<< b`, `a >>> b` | Rotations. | `<<<: op(a: T, b: U)` |
| `a == b`, `a != b` | Equal, not equal. | `==: op(a: T, b: T)` |
| `a < b`, `a <= b`, `a > b`, `a >= b` | Less than, less than or equal, greater than, greater than or equal. | `<: op(a: T, b: T)` |
| [`a && b`, `a \|\| b`](bool.md) | Logical and and or. `b` runs only when `a` does not decide. | |
| [`!a`](bool.md) | Logical not. | |
| [`a is p`](is.md) | Tests `a` against the pattern `p`. | |
| [`a = b`](assignment.md) | Assignment. | |
| [`a += b`](assignment.md) and the others | Operate and assign, with `+=`, `-=`, `*=`, `/=`, `%=`, `+%=`, `-%=`, `*%=`, `&=`, `\|=`, `^=`, `<<=`, `>>=`, `<<<=`, and `>>>=`. | `+=: op(mut self, b: U)` |
| [`@a`](address.md) | The address of `a`. | |
| [`*a`](address.md) | The place a pointer points to. | `*: op(self)` |
| `a.b` | A member, also through a pointer. | |
| [`a[i]`](array.md) | An element of an array, a pointer, or a string. | `[]: op(self, i: I)` |
| [`f(x)`](calls.md) | A call. | |
| [`a?`](question.md) | Unwraps a value, or returns early from the function. | `?: op(own self)` |
| [`own a`](own.md) | Moves `a` where a plain use would not, such as out of a place reached through a pointer. | |
| [`atomic ...`](atomic.md) | An atomic load, store, update, or fence. | |

## Declaring operators

Records, enums, and unions can declare the arithmetic, wrapping, bitwise, shift, rotation, and comparison operators. They can also declare prefix `-`, `+`, and `~`, the compound assignments, `*`, `[]`, `?`, and the loop operators `in` and `for`.

A declared operator keeps the [precedence](#precedence) of the built-in one. `=`, `!`, `&&`, `||`, `is`, `@`, `.`, and calls cannot be declared.

## Other symbols

| Symbol | Meaning |
| --- | --- |
| `a..b` | The values from `a` up to but not including `b`, in [`for`](for.md) loops and [patterns](is.md). |
| `a..=b` | The values from `a` up to and including `b`, in `for` loops and patterns. |
| `...` | Extra C arguments in an [`ext`](ext.md) function, a typed variadic parameter, and spreading arguments in a [call](calls.md). |
| `->` | The result type of a [function](fun.md) or [function type](function-types.md). |
| `=>` | An expression body, a [lambda](lambdas.md) body, or a [`match`](match.md) arm. |
| `:` | Separates a name from what it declares, and a binding from its type. |
| `,` | Separates arguments, elements, and members on one line. |
| `{ }` | A block or body, and a hole in an interpolated string. |
| `[ ]` | Array literals, type arguments, and indexing. |
| `( )` | Grouping, calls, and parameter lists. |

Ranges are not values. `..` and `..=` appear only in `for` loops and patterns.

## Conditions of `when`

The conditions of [`when`](when.md), `use when`, and `[When."..."]` project tables have their own small set of operators. These are `!`, `&&`, `||`, and parentheses, with `!` binding tightest and `||` loosest.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot start a line with '&&' | A line starts with a binary operator, an assignment, `is`, `&&`, `\|\|`, or `=>`. |
| Cannot use values as statements | A line that continues an expression starts with a prefix operator, which starts a new statement instead. |
| Cannot declare '&&' operators | A type declares an operator that cannot be declared. |

## See also

- [Arithmetic](../numbers.md#arithmetic) and [Comparisons](../numbers.md#comparisons) in the guide
- [Operators](../operators.md) in the guide, for declaring them
- [Assignment](assignment.md), [`is` and patterns](is.md), [`@` and `*`](address.md), [`?`](question.md)
- [Lines and separators](lines.md)
