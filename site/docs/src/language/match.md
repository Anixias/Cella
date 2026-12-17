# `match`

`match` compares a value against a list of patterns, and runs or gives the arm of the first one that fits.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	for n in [0, 4, 9, 30]
	{
		match n
		{
			0 => printLine("none")
			1..5, 9 => printLine("few")
			else => printLine("many")
		}
	}
}
```

```output
none
few
few
many
```

## Syntax

```forms
match value
{
	pattern => statement
	pattern, pattern => statement
	pattern if condition => statement
	else => statement
}

match value { pattern => expression, else => expression }
```

## Arms

Arms are tried from top to bottom, and the first one whose pattern fits runs. They go on separate lines, or on one line separated by commas, but not both.

An `else` arm fits every value. It must be the last arm, and a match has at most one. A `_` arm is an error, since `_` is only a part inside parentheses.

An arm that can never run is an error, such as one after `else` or one for a value an earlier arm already matched.

## Patterns

| Pattern | Fits |
| --- | --- |
| `3`, `'a'`, `limit + 1` | a value equal to it, wherever `==` works |
| `1..10`, `'a'..='z'` | a value in the range |
| `> 10`, `<= 0`, `!= 7` | a value that compares that way |
| `miss`, `hit(> 5)` | an enum case, with patterns for its payload |
| `Point(x: 0, val y)` | a record whose fields fit |
| `_` | anything, only inside a payload or a record |
| `val n`, `var n`, `@n` | anything, named `n`, only inside a payload or a record |

An arm with several patterns cannot bind names, and a name can be bound only once per pattern.

## Guards

`if` after a pattern adds a guard. The arm runs only when the pattern fits and the condition is true. The condition can use the pattern's bindings, and names an [`is`](is.md) binds in the guard can be used in the arm.

```celvi
~ mod example
~
~ use std.io.printLine
~
Hit: enum
{
	miss
	hit(amount: i32)
}

score: fun(h: Hit) -> i32 => match h
{
	hit(val n) if n > 50 => 3
	hit(1..10) => 1
	hit(_) => 2
	miss => 0
}

main: fun
{
	printLine("{score(Hit.hit(90))} {score(Hit.hit(5))} {score(Hit.miss)}")
}
```

```output
3 1 0
```

## Covering every value

A match statement does not need to cover every value. When no arm fits, it does nothing.

A match expression must cover every value. The compiler counts enum cases, the values of `bool`, integers, and `char`, and record fields. Anything else needs an `else`.

```celvi
~ mod example
~
~ use std.io.printLine
~
sign: fun(n: i32) -> i32 => match n
{
	< 0 => -1
	0 => 0
	> 0 => 1
}

main: fun
{
	printLine("{sign(-5)} {sign(0)} {sign(9)}")
}
```

```output
-1 0 1
```

## Arms for some builds

A [`when`](when.md) block among the arms holds arms that exist only in some builds.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use '_' as a value | An arm's whole pattern is `_`. |

## See also

- [Pattern matching](../pattern-matching.md) in the guide
- [`is` and patterns](is.md)
- [`if`](if.md), [`when`](when.md)
