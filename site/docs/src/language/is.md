# `is` and patterns

`value is pattern` is `true` when the value fits the pattern. The same patterns choose the arms of a [`match`](match.md).

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val n = 7
	val c = 'k'
	printLine("{n is 1..10} {n is > 7} {n is != 3} {c is 'a'..='z'}")
}
```

```output
true false true true
```

## Syntax

```forms
value is pattern

match value
{
	pattern => statement
	pattern, pattern => statement
	pattern if condition => statement
}
```

Patterns:

```forms
value
low..high
low..=high
< value   <= value   > value   >= value   != value
case
case(pattern, pattern)
Enum.case(pattern)
Type(field: pattern, field: pattern)
Type
Type name
Type @name
```

Inside the parentheses of a case or record pattern:

```forms
_
val name
var name
@name
pattern val name
Type(val field)
Type(field: val name)
```

## Where patterns appear

Patterns appear after `is` and in the arms of a `match`, nowhere else. Several patterns separated by commas, and `if` guards, exist only in `match` arms. With `is`, `||` and `&&` combine tests instead.

The input is evaluated once. A pattern's values are evaluated only when it is tried, from left to right. A `match` tries its arms from top to bottom.

## Values and ranges

| Pattern | Fits |
| --- | --- |
| `value` | Values `==` to it |
| `low..high` | Values from `low` up to but not including `high` |
| `low..=high` | Values from `low` to `high`, `high` included |
| `< x`, `<= x`, `> x`, `>= x`, `!= x` | Values that compare that way with `x` |

A value pattern is any expression. It works for every type whose `==` resolves, built in or declared. A name in a pattern is always a value, such as a constant, a local, a parameter, or a case, never a new variable. There is no `== x` pattern, since a value pattern does that.

A value pattern ends before a comparison, `is`, `&&`, or `||`, so such an expression needs parentheses, as in `flag is (x > 3)`. `|` in a pattern is bitwise or, so `x is 2 | 4` compares with 6.

A range works for any type with `<=` and `<`, such as integers, `char`, and floats. A float compared exactly, by a value pattern or `!=`, gets a warning.

## Cases and records

A case name fits values of that case, bare or with its enum's name. A case with values takes one pattern for each, in order, and any pattern fits there, other cases included. Payload values are positional and cannot be named.

A record pattern is the type's name with `field: pattern` pairs in parentheses. Fields left out are not checked.

`_` fits any value and binds nothing. It goes only inside the parentheses of a case or record pattern, in place of a payload value or a field's pattern. A field left out already fits anything, so `field: _` is redundant. On its own, `_` is an error, and a `match` arm that fits every other value is `else`. Parentheses with no field names and no bindings, as in `Point(1, 1)`, are a value pattern compared with `==`.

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

Shot: enum
{
	miss
	hit(at: Point, damage: i32)
}

score: fun(shot: Shot) -> i32 => match shot
{
	hit(Point(x: 0), > 50) => 3
	hit(_, 1..=50) => 2
	hit(_, _) => 1
	miss => 0
}

main: fun
{
	val hits = [Shot.hit(Point(0, 4), 60), Shot.hit(Point(2, 5), 10), Shot.hit(Point(2, 5), 90), Shot.miss]
	for shot in hits
		printLine("{score(shot)}")
}
```

```output
3
2
1
0
```

## Type tests

On a [trait object](dyn.md), `Type` tests which type it holds. `Type name` binds a read-only pointer to it as that type, and `Type @name` binds one that can write when the trait object is a `dyn[mut K]`. A record pattern checks its fields as well. On any other value, a type name is not a pattern.

## Bindings

Bindings go inside the parentheses of a case or record pattern.

| Binding | Binds |
| --- | --- |
| `val name` | The part by value, a copy if it copies and moved out otherwise |
| `var name` | The same, and it can change without changing the input |
| `@name` | A pointer to the part, a `ptr` when the input can change and an `imm` otherwise |
| `Type(val field)` | The field, under its own name |
| `Type(field: val name)` | The field, under another name |
| `pattern val name` | The part, once it fits the pattern, as in `hit(1..10 val n)` |

Writing through an `@` binding changes the input. A `val` binding cannot be assigned. Values without field names next to a binding are an error.

Outside parentheses, only type tests bind, so `x is val n` and a `1..10 val n =>` arm are errors. A name can be bound once per pattern. An arm with several patterns cannot bind.

```celvi
~ mod example
~
~ use std.io.printLine
~
~ Point: rec
~ {
~ 	x: i32
~ 	y: i32
~ }
~
~ Shot: enum
~ {
~ 	miss
~ 	hit(at: Point, damage: i32)
~ }
~
bonus: fun(shot: Shot) -> i32 => match shot
{
	hit(Point(val x) val at, 1..=50 val damage) if x > 0 => at.y + damage
	else => 0
}

main: fun
{
	val shot = Shot.hit(Point(2, 5), 10)
	printLine("{bonus(shot)}")
	if shot is hit(_, val damage) && damage > 5
		printLine("damage {damage}")
}
```

```output
15
damage 10
```

## Moving parts out

A binding that moves a part out takes the whole input. The input must be a value the function owns, such as a local, a parameter, or a temporary. The parts left unbound are destroyed at the end of the arm, or at the end of the body of the `if` with the `is`. A binding cannot move a part out through a pointer, or in an arm with a guard.

An `@` binding into a temporary input, such as the result of a call, keeps the temporary until the end of the block.

## Scope of bindings

The bindings of a `match` arm exist in its guard and its body.

The bindings of an `is` exist where the test is known to have passed. That is on the right of `&&`, in the body of the `if` or `while` whose condition holds it, and in the `match` arm whose guard holds it. Such a guard cannot bind a name of the arm's pattern again.

`!` turns this around. Where `!(x is Foo f)` is known to have failed, the test passed: in the `else` of its `if`, and on the right of a `||` that follows it. When the body of an `if` without an `else` always leaves, through `ret`, `break`, `cont` or a call that never returns, the rest of the block knows its condition failed. The bindings exist nowhere else.

```celvi
~ mod example
~
~ use std.io.printLine
~
Node: enum
{
	end
	link(value: i32, next: ptr[Node])
}

main: fun
{
	var last = Node.end
	var middle = Node.link(2, @last)
	var current = Node.link(1, @middle)
	var total = 0
	while current is link(val value, val next)
	{
		total += value
		current = *next
	}

	printLine("total {total}")
}
```

```output
total 3
```

```celvi
~ mod example
~
~ use std.io.printLine
~
Shape: enum
{
	empty
	circle(radius: i32)
}

doubled: fun(shape: Shape) -> i32
{
	if !(shape is circle(val r))
		ret 0

	ret r * 2
}

main: fun
{
	printLine("{doubled(Shape.circle(5))} {doubled(Shape.empty)}")
}
```

```output
10 0
```

## Diagnostics

| Message | Cause |
| --- | --- |
| No operation defined for '==' between 'Size' and 'Size' | A value pattern's type has no `==`. |
| No operation defined for '<=' between 'W' and 'W' | A range's type has no `<=` or `<`. |
| Float patterns compare exactly | A float is compared exactly, by a value pattern or `!=`. This is a warning. |
| 'Hit.hit' holds 1 value: amount | A case pattern has the wrong number of patterns. |
| 'Hit.miss' holds no values | A case without values has patterns. |
| Expected a case of 'Hit' | A case pattern names a case of another enum. |
| 'Hit' has no case 'fly' | A case pattern names a case the enum does not have. |
| Cannot name payload values | A case pattern names its values. |
| Type 'Point' has no member 'z' | A record pattern names a field the type does not have. |
| 'secret' is private to its type | A record pattern names a private field. |
| Expected 'Point' | A record pattern names a type other than the input's. |
| Expected a field name | A record pattern has values without field names next to a binding. |
| Cannot use types as values | A type name is a pattern on a value that is not a trait object. |
| 'n' is bound more than once | A pattern binds a name twice, or a guard binds a name of its arm's pattern again. |
| Cannot bind names in arms with several patterns | An arm with several patterns binds a name. |
| Cannot reassign read-only pattern bindings | A `val` binding is assigned. |
| Cannot copy 'Buffer' | A binding moves a part out through a pointer. |
| Cannot move values in arms with 'if' | A binding moves a part out in an arm with a guard. |
| Symbol 'n' not found in this scope | A binding is used where its test is not known to have passed. |
| Cannot use '_' as a value | `_` is a whole pattern instead of a part inside parentheses. |
| Redundant 'y: _' | A record pattern gives a field `_`, which leaving the field out already means. This is a hint. |

## See also

- [Pattern matching](../pattern-matching.md) and [The `is` operator](../pattern-matching.md#the-is-operator) in the guide
- [`match`](match.md), [`if`](if.md), [`while` and `do`](while.md), [`dyn`](dyn.md), [`typeOf`](typeof.md)
- [Testing the type](../trait-objects.md#testing-the-type) and [Moving parts out](../pattern-matching.md#moving-parts-out) in the guide
