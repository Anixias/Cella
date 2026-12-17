# Assignment

`=` stores a new value in a place. A compound assignment such as `+=` combines the value already there with another one.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	var a = 0
	var b = 0
	a = b = 3
	a += 4
	b <<= 2
	printLine("{a} {b}")
}
```

```output
7 12
```

## Syntax

```forms
place = value
place operator= value
place = place = value
```

Compound assignments:

```forms
+=   -=   *=   /=   %=   +%=   -%=   *%=
&=   |=   ^=   <<=   >>=   <<<=   >>>=
```

## Places

Only some places can be assigned.

| Place | Can be assigned |
| --- | --- |
| A `var`, local or module-level, and its fields and elements | Yes |
| A function's parameter, and its fields and elements | Yes |
| A place reached through a `ptr`, such as `*p`, `p.field`, or `p[i]` | Yes |
| A property with a setter | Yes |
| The place behind the `ptr` that a type's `[]` or `*` operator returns | Yes |
| A `val`, a constant, or a field or element of either | No |
| A plain `self` receiver, an operator's operands, and their fields | No |
| Anything reached through an `imm` | No |
| A property without a setter | No |
| A value that is not stored, such as a literal, a call, or an operator's result | No |
| A function | No |
| `_` | No |

`*p = value` replaces the whole value a pointer points to, and `p.field = value` changes one field of it. `.` looks through one pointer.

`val _ = expression` runs an expression and drops its value.

```celvi
~ mod example
~
~ use std.io.printLine
~
Gauge: rec
{
	level: i32

	percent: prop i32
	{
		get(self) => self.level * 100
		set(mut self, value)
		{
			self.level = value / 100
		}
	}
}

empty: fun(gauge: ptr[Gauge])
{
	gauge.level = 0
}

main: fun
{
	var gauge = Gauge(1)
	gauge.percent += 250
	printLine("{gauge.level}")
	empty(@gauge)
	printLine("{gauge.level}")
}
```

```output
3
0
```

## Values

The value must convert to the place's type. A value that cannot be copied moves.

When the old value of a place has a destructor, assigning to the place destroys the old value after the right side has run.

## Compound assignment

`x += y` works like `x = x + y` with `x` evaluated once, and so do the other compound forms. The right side must convert to the left side's type without loss. A shift or rotation amount is the exception, and can be any integer type. A compound assignment is checked for overflow and division by zero like its operator.

A type declares its compound assignments one by one, as `+=: op(mut self, value: T)`. Declaring `+` does not give `+=`. `=` itself cannot be declared.

## Assignments as values

An assignment is an expression, and its value is the place's new value. An assignment to a property is the exception, and gives no value.

`x = y = 10` stores 10 in `y` and then in `x`, and `count += 4` can be passed as an argument. Assignment binds loosest of all operators.

```celvi
~ mod example
~
~ use std.io.printLine
~
twice: fun(n: i32) -> i32 => n * 2

main: fun
{
	var count = 1
	val doubled = twice(count += 4)
	printLine("{count} {doubled}")
}
```

```output
5 10
```

## Setting a `val` later

A `val` declared without a value takes it from one later assignment. That assignment is made exactly once on every path before the `val` is read.

## Evaluation order

The parts of an assignment run in this order:

1. The expressions inside the place, such as indices and the pointer in `*p`, from left to right.
2. The right side.
3. The access to the place. It runs bounds checks, `[]` and `*` operators, a property's getter for a compound assignment, the read of the old value, and the write.

So in `total += bump()`, a change that `bump` makes to `total` counts.

```celvi
~ mod example
~
~ use std.io.printLine
~
total: var i32 = 1

bump: fun -> i32
{
	total = 100
	ret 5
}

main: fun
{
	total += bump()
	printLine("{total}")
}
```

```output
105
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot reassign values | A `val`, a constant, or a field or element of either is assigned, or a `val` declared without a value is assigned a second time. |
| Cannot reassign read-only parameters | A plain `self` receiver, an operator's operand, or one of their fields is assigned. |
| Cannot write through read-only pointers | Something reached through an `imm` is assigned. |
| Cannot reassign read-only properties | A property without a setter is assigned. |
| Cannot assign to unstored values | A value that is not stored is assigned. |
| Cannot reassign functions | A function is assigned. |
| Cannot use '_' as a value | `_` is assigned. |
| Cannot convert type 'float literal' to 'i32' | The value does not convert to the place's type. |
| Cannot convert type 'i32' to 'u8' | The right side of a compound assignment does not convert without loss. |
| No operation defined for '+=' between 'Point' and 'Point' | A type declares `+` but not `+=`. |
| 'hero.health = 5' doesn't return a value | An assignment to a property is used as a value. |
| Cannot use uninitialized values | A `val` declared without a value is read before its assignment. |

## See also

- [Assignment](../variables.md#assignment) and [Compound assignment](../numbers.md#compound-assignment) in the guide
- [`val` and `var`](val.md), [`prop`, `get` and `set`](prop.md), [`@` and `*`](address.md), [Operators and precedence](operators.md)
- [Declaring compound assignments](../operators.md#compound-assignment) in the guide
