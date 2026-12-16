# `is` and patterns

`value is pattern` is `true` when the value fits the pattern, and the same patterns choose the arms of a [`match`](match.md).

## Forms

```text
value is pattern

match value
{
	pattern => statement
	pattern, pattern => statement
	pattern if condition => statement
}
```

Patterns:

```text
value
low..high
low..=high
< value   <= value   > value   >= value   != value
_
case
case(pattern, pattern)
Enum.case(pattern)
Type(field: pattern, field: pattern)
Type
Type name
Type @name
```

Bindings, inside the parentheses of a case or record pattern:

```text
val name
var name
@name
pattern val name
Type(val field)
Type(field: val name)
```

## Rules

- Patterns appear after `is` and in the arms of a `match`, nowhere else. Several patterns separated by commas and `if` guards exist only in `match` arms; with `is`, use `||` and `&&`.
- A value pattern is any expression, and fits when the input is `==` to it. It works for every type whose `==` resolves, built in or declared: "No operation defined for '==' between 'Size' and 'Size'". A name in a pattern is always a value, such as a constant, a local, a parameter or a case, never a new variable.
- A value pattern ends before a comparison, `is`, `&&` or `||`, so such an expression needs parentheses: `flag is (x > 3)`. `|` in a pattern is bitwise or, so `x is 2 | 4` compares with 6.
- `low..high` fits values from `low` up to but not including `high`, and `low..=high` includes `high`. A range works for any type with `<=` and `<`, such as integers, `char` and floats: "No operation defined for '<=' between 'W' and 'W'".
- `< x`, `<= x`, `> x`, `>= x` and `!= x` fit the values that compare that way. There is no `== x`; a value pattern does that.
- A float compared exactly, by a value pattern or `!=`, gets the `FloatPattern` warning "Float patterns compare exactly".
- `_` fits anything and binds nothing.
- A case name fits values of that case, bare or with its enum's name. A case with values takes one pattern for each, in order, and any pattern fits there, other cases included. The mistakes are "'Hit.hit' holds 1 value: amount", "'Hit.miss' holds no values", "Expected a case of 'Hit'" and "'Hit' has no case 'fly'". Payload values are positional: "Cannot name payload values".
- A record pattern is the type's name with `field: pattern` pairs in parentheses, and fields left out aren't checked: "Type 'Point' has no member 'z'", "'secret' is private to its type", "Expected 'Point'". Parentheses with no field names and no bindings, as in `Point(1, 1)`, are a value pattern compared with `==`. Values without field names next to a binding are "Expected a field name".
- On a [trait object](dyn.md), `Type` tests which type it holds, `Type name` binds a read-only pointer to it as that type, and `Type @name` binds one that can write when the object was reached through a `ptr`. A record pattern checks its fields as well. On any other value a type name isn't a pattern: "Cannot use types as values".
- Bindings go inside the parentheses of a case or record pattern:
  - `val name` takes the part by value: a copy if it copies, and moved out otherwise.
  - `var name` does the same, and can be changed without changing the input.
  - `@name` is a pointer to the part, so writing through it changes the input. It's a `ptr` when the input can change and an `imm` otherwise.
- `val field` in a record pattern binds the field under its own name, and `field: val name` under another. A pattern followed by a binding tests and binds at once: `hit(1..10 val n)`.
- Outside parentheses only type tests bind, so `x is val n` and a `1..10 val n =>` arm are errors. A name can be bound once per pattern: "'n' is bound more than once". An arm with several patterns can't bind: "Cannot bind names in arms with several patterns". A `val` binding can't be assigned: "Cannot reassign read-only pattern bindings".
- A binding that moves a part out takes the whole input, which must be a value the function owns, such as a local, a parameter or a temporary. The parts left unbound are destroyed at the end of the arm, or of the body of the `if` with the `is`. Through a pointer it's "Cannot copy 'Buffer'", and in an arm with a guard "Cannot move values in arms with 'if'".
- An `@` binding into a temporary input, such as the result of a call, keeps the temporary until the end of the block.
- The bindings of a `match` arm exist in its guard and its body. Those of `is` exist where the test is known to have passed: on the right of `&&`, in the body of the `if` or `while` whose condition holds it, and in the `match` arm whose guard holds it, which can't bind a name of the arm's pattern again: "'n' is bound more than once". Not in an `else`, after `||`, under `!`, or after the statement: "Symbol 'n' not found in this scope".
- The input is evaluated once. A pattern's values are evaluated only when it's tried, from left to right, and a `match` tries its arms from top to bottom.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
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

Node: enum
{
	end
	link(value: i32, next: ptr[Node])
}

score: fun(shot: Shot) -> i32 => match shot
{
	hit(Point(x: 0), > 50) => 3
	hit(Point(val x) val at, 1..=50 val damage) if x > 0 => at.y + damage
	hit(_, _) => 1
	miss => 0
}

main: fun
{
	val n = 7
	val c = 'k'
	printf("%d %d %d %d\n", n is 1..10, n is > 7, n is != 3, c is 'a'..='z')

	val shot = Shot.hit(Point(2, 5), 10)
	printf("%d %d\n", score(shot), score(Shot.hit(Point(0, 0), 60)))
	if shot is hit(_, val damage) && damage > 5
		printf("damage %d\n", damage)

	var last = Node.end
	var middle = Node.link(2, @last)
	var current = Node.link(1, @middle)
	var total = 0
	while current is link(val value, val next)
	{
		total += value
		current = *next
	}

	printf("total %d\n", total)
}
```

```output
1 0 1 1
15 3
damage 10
total 3
```

## See also

- [Pattern matching](../pattern-matching.md) and [The `is` operator](../pattern-matching.md#the-is-operator) in the guide
- [`match`](match.md), [`if`](if.md), [`while` and `do`](while.md), [`dyn`](dyn.md)
- [Testing the type](../trait-objects.md#testing-the-type) and [Moving parts out](../pattern-matching.md#moving-parts-out) in the guide
