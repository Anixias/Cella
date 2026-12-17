# Assignment

`=` stores a new value in a place, and a compound assignment such as `+=` combines the value already there with another one.

## Forms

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

## Rules

- A place is a `var`, local or module-level, a function's parameter, a field or element of one, a place reached through a `ptr` (`*p`, `p.field`, `p[i]`), a property with a setter, or the place behind the `ptr` that a type's `[]` or `*` operator returns.
- These aren't places that can be assigned:
  - a `val`, a constant, or a field or element of either: "Cannot reassign values";
  - a plain `self` receiver, an operator's operands, and their fields: "Cannot reassign read-only parameters";
  - anything reached through an `imm`: "Cannot write through read-only pointers";
  - a property without a setter: "Cannot reassign read-only properties";
  - a value that isn't stored, such as a literal, a call or an operator's result: "Cannot assign to unstored values";
  - a function: "Cannot reassign functions".
- The value must convert to the place's type: "Cannot convert type 'float literal' to 'i32'".
- `x += y` works like `x = x + y` with `x` evaluated once, and so do the other compound forms. The right side must convert to the left side's type without loss, except a shift or rotation amount, which can be any integer type: "Cannot convert type 'i32' to 'u8'". It's checked for overflow and division by zero like the operator.
- A type declares its compound assignments one by one, as `+=: op(mut self, value: T)`; declaring `+` doesn't give `+=`: "No operation defined for '+=' between 'Point' and 'Point'". `=` itself can't be declared.
- An assignment is an expression, and its value is the place's new value, except for a property, whose assignment gives no value: "'hero.health = 5' doesn't return a value". For example, `x = y = 10` stores 10 in `y` and then in `x`, and `count += 4` can be passed as an argument. It binds loosest of all operators.
- A `val` declared without a value takes it from one later assignment, made exactly once on every path before it's read. Another one is "Cannot reassign values", and a read before it is "Cannot use uninitialized values".
- The parts of an assignment run in this order: first the expressions inside the place, such as indices and the pointer in `*p`, from left to right; then the right side; then the access to the place, which runs bounds checks, `[]` and `*` operators, a property's getter for a compound assignment, the read of the old value and the write. So in `counter += bump()`, a change `bump` makes to `counter` counts.
- Assigning to a place whose old value has a destructor destroys the old value after the right side has run. Assigning a value that can't be copied moves it.
- `*p = value` replaces the whole value a pointer points to, and `p.field = value` changes one field of it; `.` looks through one pointer.
- `_` can't be assigned: "Cannot use '_' as a value". To run an expression and drop its value, write `val _ = expression`.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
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

total: var i32 = 1

bump: fun -> i32
{
	total = 100
	ret 5
}

empty: fun(gauge: ptr[Gauge])
{
	gauge.level = 0
}

main: fun
{
	var a = 0
	var b = 0
	a = b = 3
	a += 4
	b <<= 2
	printf("%d %d\n", a, b)
	printf("%d\n", a -= 1)

	total += bump()
	printf("%d\n", total)

	var gauge = Gauge(1)
	gauge.percent += 250
	printf("%d\n", gauge.level)
	empty(@gauge)
	printf("%d\n", gauge.level)
}
```

```output
7 12
6
105
3
0
```

## See also

- [Assignment](../variables.md#assignment) and [Compound assignment](../numbers.md#compound-assignment) in the guide
- [`val` and `var`](val.md), [`prop`, `get` and `set`](prop.md), [`@` and `*`](address.md), [Operators and precedence](operators.md)
- [Declaring compound assignments](../operators.md#compound-assignment) in the guide
