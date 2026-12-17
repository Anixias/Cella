# Operators and precedence

Operators combine values into expressions; this page lists every operator and symbol, how tightly each binds, and which ones a type can declare.

## Forms

```forms
left operator right
operator operand
operand?
value is pattern
place = value
place operator= value
```

## Rules

- An operator on a higher row of the [precedence table](#precedence) binds tighter. Prefix operators group right to left, postfix and binary ones left to right, and assignments right to left, so `a = b = 5` stores 5 in `b` and then in `a`.
- Unlike C, `&`, `^` and `|` bind tighter than comparisons, so a mask test needs no parentheses: `flags & mask == mask` is `(flags & mask) == mask`, and `1 | 2 == 3` is `(1 | 2) == 3`. As in C, shifts bind looser than `+` and `-`: `1 + 2 << 1` is 6.
- Postfix operators bind tighter than prefix ones: `*p.next` is `*(p.next)`, `@values[i]` is `@(values[i])` and `-parse(a)?` is `-(parse(a)?)`.
- A run of `<`, `<=`, `>` and `>=` is one chained comparison: `a < b <= c` means `a < b && b <= c`, with `b` evaluated once. `==` and `!=` chain the same way among themselves, so `a == b == c` compares three values. A chain stops at the first comparison that's false, and the operands after it don't run.
- `is` sits between the comparisons and `==`. Its left side can be arithmetic or a comparison, and its result can be compared with `==`, as in `a is circle(_) == b is circle(_)`. It doesn't chain: `x is 1 is true` is an error.
- Operands run from left to right, whatever the precedence. `&&` and `||` run their right side only when it's needed; `&`, `|` and `^` on `bool` always run both sides.
- A new line ends an expression, so a line can't start with a binary operator, an assignment, `is`, `&&`, `||` or `=>`: "Cannot start a line with '&&'". Break the line after the operator instead. `-`, `+`, `*`, `!`, `~` and `@` can start a line, but there they are prefix operators that start a new statement: "Cannot use values as statements". [Lines and separators](lines.md) has the full rules.
- Records, enums and unions can declare the arithmetic, wrapping, bitwise, shift, rotation and comparison operators, prefix `-`, `+` and `~`, the compound assignments, `*`, `[]`, `?`, and the loop operators `in` and `for`. A declared operator keeps the precedence of the built-in one. `=`, `!`, `&&`, `||`, `is`, `@`, `.` and calls can't be declared: "Cannot declare '&&' operators".
- Ranges aren't values: `..` and `..=` appear only in `for` loops and patterns.
- The conditions of [`when`](when.md), `use when` and `[When."..."]` project tables have their own small set of operators: `!`, `&&`, `||` and parentheses, with `!` binding tightest and `||` loosest.

## Precedence

From tightest to loosest:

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
| 10 | `is` | doesn't chain |
| 11 | `==`, `!=` | chained |
| 12 | `&&` | left to right |
| 13 | `\|\|` | left to right |
| 14 | `=` and the compound assignments | right to left |

## Operators

| Operator | Meaning | Declared as |
| --- | --- | --- |
| [`a + b`, `a - b`, `a * b`, `a / b`, `a % b`](integers.md) | Addition, subtraction, multiplication, division, remainder. | `+: op(a: T, b: T)` |
| [`a +% b`, `a -% b`, `a *% b`](integers.md) | Addition, subtraction and multiplication that wrap around in every build. | `+%: op(a: T, b: T)` |
| `-a`, `+a` | Negation, and the value unchanged. | `-: op(self)` |
| [`a & b`, `a \| b`, `a ^ b`](integers.md) | Bitwise and, or and exclusive or. On `bool`, and and or without short-circuiting, and true when the two differ. | `&: op(a: T, b: T)` |
| `~a` | Bitwise not. | `~: op(self)` |
| `a << b`, `a >> b` | Shifts. A right shift of a signed value keeps the sign bit. | `<<: op(a: T, b: U)` |
| `a <<< b`, `a >>> b` | Rotations. | `<<<: op(a: T, b: U)` |
| `a == b`, `a != b` | Equal, not equal. | `==: op(a: T, b: T)` |
| `a < b`, `a <= b`, `a > b`, `a >= b` | Less than, less than or equal, greater than, greater than or equal. | `<: op(a: T, b: T)` |
| [`a && b`, `a \|\| b`](bool.md) | Logical and and or; `b` runs only when `a` doesn't decide. | |
| [`!a`](bool.md) | Logical not. | |
| [`a is p`](is.md) | Tests `a` against the pattern `p`. | |
| [`a = b`](assignment.md) | Assignment. | |
| [`a += b`](assignment.md) and the others | Operate and assign: `+=`, `-=`, `*=`, `/=`, `%=`, `+%=`, `-%=`, `*%=`, `&=`, `\|=`, `^=`, `<<=`, `>>=`, `<<<=`, `>>>=`. | `+=: op(mut self, b: U)` |
| [`@a`](address.md) | The address of `a`. | |
| [`*a`](address.md) | The place a pointer points to. | `*: op(self)` |
| `a.b` | A member, also through a pointer. | |
| [`a[i]`](array.md) | An element of an array, a pointer or a string. | `[]: op(self, i: I)` |
| [`f(x)`](calls.md) | A call. | |
| [`a?`](question.md) | Unwraps a value, or returns early from the function. | `?: op(own self)` |
| [`own a`](own.md) | Moves `a` where a plain use wouldn't, such as out of a place reached through a pointer. | |
| [`atomic ...`](atomic.md) | An atomic load, store, update or fence. | |

## Other symbols

| Symbol | Meaning |
| --- | --- |
| `a..b` | The values from `a` up to but not including `b`, in [`for`](for.md) loops and [patterns](is.md). |
| `a..=b` | The values from `a` up to and including `b`, in `for` loops and patterns. |
| `...` | Extra C arguments in an [`ext`](ext.md) function, a typed variadic parameter, and spreading arguments in a [call](calls.md). |
| `->` | The result type of a [function](fun.md) or [function type](function-types.md). |
| `=>` | An expression body, a [lambda](lambdas.md) body or a [`match`](match.md) arm. |
| `:` | Separates a name from what it declares, and a binding from its type. |
| `,` | Separates arguments, elements, and members on one line. |
| `{ }` | A block or body, and a hole in an interpolated string. |
| `[ ]` | Array literals, type arguments and indexing. |
| `( )` | Grouping, calls and parameter lists. |

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
trace: fun(value: i32) -> i32
{
	printf("[%d]", value)
	ret value
}

main: fun
{
	val flags = 0b0110
	val mask = 0b0100
	printf("%d %d %d\n", flags & mask == mask, 1 | 2 == 3, 1 + 2 << 1)
	printf(" %d\n", 1 < trace(5) <= 10)
	printf(" %d\n", trace(3) < trace(2) < trace(1))
	printf("%d %d\n", 2 == 2 != 3, flags + 1 is 7)

	var a = 0
	var b = 0
	a = b = 5
	printf("%d %d\n", a, b)
}
```

```output
1 1 6
[5] 1
[3][2] 0
1 1
5 5
```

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

## See also

- [Arithmetic](../numbers.md#arithmetic) and [Comparisons](../numbers.md#comparisons) in the guide
- [Operators](../operators.md) in the guide, for declaring them
- [Assignment](assignment.md), [`is` and patterns](is.md), [`@` and `*`](address.md), [`?`](question.md)
- [Lines and separators](lines.md)
