# `match`

`match` compares a value against a list of patterns, and runs or gives the arm of the first one that fits.

## Forms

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

## Rules

- Arms are tried from top to bottom, and the first one whose pattern fits runs. They go on separate lines, or on one line separated by commas, but not both.
- An `else` arm fits every value. It must be the last arm, and a match has at most one.
- A match statement doesn't need to cover every value; when no arm fits, it does nothing. A match expression must: the compiler counts enum cases, the values of `bool`, integers and `char`, and record fields, and anything else needs an `else`.
- An arm that can never run is an error, such as one after `else`, or a value an earlier arm already matched.
- `if` after a pattern adds a guard. The arm runs only when the pattern fits and the condition is true, and the condition can use the pattern's bindings. Names an [`is`](is.md) binds in the guard can be used in the arm.
- An arm with several patterns can't bind names, and a name can be bound only once per pattern.
- A `when` block among the arms holds arms that exist only in some builds.

## Patterns

| Pattern | Fits |
| --- | --- |
| `3`, `'a'`, `limit + 1` | a value equal to it, wherever `==` works |
| `1..10`, `'a'..='z'` | a value in the range |
| `> 10`, `<= 0`, `!= 7` | a value that compares that way |
| `miss`, `hit(> 5)` | an enum case, with patterns for its payload |
| `Point(x: 0, val y)` | a record whose fields fit |
| `_` | anything |
| `val n`, `var n`, `@n` | anything, named `n`; only inside a payload or a record |

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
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
	for n in [0, 4, 9, 30]
	{
		match n
		{
			0 => printf("none\n")
			1..5, 9 => printf("few\n")
			else => printf("many\n")
		}
	}

	printf("%d %d %d\n", score(Hit.hit(90)), score(Hit.hit(5)), score(Hit.miss))
}
```

```output
none
few
few
many
3 1 0
```

## See also

- [Pattern matching](../pattern-matching.md) in the guide
- [`is` and patterns](is.md)
- [`if`](if.md), [`when`](when.md)
