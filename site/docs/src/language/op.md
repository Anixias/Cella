# `op`

`op` declares an operator as a member of a type, so expressions such as `a + b`, `v[i]`, `*p` and `for x in v` work on the type's values.

## Forms

```forms
symbol: op(a: Type, b: Type) -> Type
symbol: op(self) -> Type
symbol=: op(mut self, value: Type)
```

```forms
[]: op(self, index: Type) -> imm[Element]
[]: op(mut self, index: Type) -> ptr[Element]
*: op(self) -> imm[Target]
*: op(mut self) -> ptr[Target]
```

```forms
in: op(self) -> Cursor
for: op(mut self) -> bool
for: op(mut self, item: ptr[Item]) -> bool
?: op(own self) -> Type => expression
```

## Rules

- Operators are members of records, enums and unions, declared in the type's body or in one of its `impl` blocks: "Cannot declare operators outside types". The body is a block or `=>` and an expression. A declared operator keeps the built-in one's precedence.
- These binary operators can be declared: `+` `-` `*` `/` `%`, `+%` `-%` `*%`, `&` `|` `^`, `<<` `>>` `<<<` `>>>`, and `==` `!=` `<` `<=` `>` `>=`. One takes two parameters, at least one of them of the declaring type, in either order, and no `self`: "'+' operators need a 'Point' parameter", "'!=' operators need two parameters", "Cannot take 'self' in '/' operators". Declared comparisons chain like built-in ones.
- `-`, `+` and `~` can be declared as unary operators, with `self` or `own self` as the operand: "Cannot declare '~' operators without 'self'", "Cannot take 'mut self' in '-' operators".
- Every compound assignment of a binary operator, from `+=` to `>>>=`, can be declared. It takes `mut self` and one parameter and returns nothing: "Cannot take 'self' in '-=' operators", "'*=' operators need one parameter", "Cannot return values from '/=' operators".
- `!`, `&&`, `||`, `=` and `.` can't be declared: "Cannot declare '!' operators".
- Each operator stands alone: `+` doesn't give `+=`, `==` doesn't give `!=`, and `<` doesn't give `>`. A missing one is "No operation defined for '+=' between 'Point' and 'Point'".
- An operator that a type already has for the same operand types can't be declared again: "Operator '==' between 'Color' and 'Color' is built in", "Operator '-' on 'i32' is built in". Records have no built-in operators; enums without payloads have `==` and `!=`.
- Operands are read-only inside the operator and never moved, so `a + b` doesn't use up `a` or `b`: "Cannot reassign read-only parameters".
- Two operators with the same parameter types in one type are reported at both: "'Point.<' is declared more than once with the same signature". When both operand types declare the same operator, using it is "Operation '*' between 'Matrix' and 'Vector' is ambiguous".
- `Type.symbol(operands)` calls an operator like a static function, as in `Vector.+(a, b)` or `i32.+(1, 2)`, and picks between ambiguous ones. It can't be called through a value: "Cannot call '-' through a value".
- An operator can be `pvt` like other members, and constant as `const op`. Type parameters go after the symbol, `+[T]: op`, and must be inferable from the operands: "Cannot infer 'T' from the operands of '+'".
- `[]` is an indexer. It takes a receiver and at least one parameter of any types. A type has at most one with `self` and one with `mut self`, with the same parameters and element type. The `mut self` one returns a `ptr[T]`; the `self` one returns an `imm[T]`, or a `ptr[T]` to elements outside the value. Either way, `v[i]` is the element the pointer points to. Messages include "'[]' with 'self' is declared more than once in 'Grid'", "Cannot declare '[]' operators with different parameters" and "Cannot return 'i32' from '[]' with 'mut self'". A computed element, one that isn't stored anywhere, is a method instead: "Cannot return 'bool' from '[]' with 'self'".
- `*` with a receiver and no parameters makes `*value` reach a target, in a `self` and a `mut self` form like an indexer's that also return pointers: "Cannot return 'i32' from '*' with 'self'". `.` on the value looks through it to the target's members.
- A cursor is a type that [`for`](for.md) can walk, in one of two forms. `for: op(mut self) -> bool` moves to the next element and returns `false` at the end, and `*` names the element, which the loop reads in place. `for: op(mut self, item: ptr[T]) -> bool` produces each item as a value: it fills `item` and returns `true`, or returns `false` without filling it. It writes `own *item = value` when `T` has a destructor, since the slot holds nothing yet. The loop owns each produced item and drops it at the end of the step unless the body moves it; `for @x` points at it. Messages: "Cannot take 'self' in 'for' operators", "Cannot take 'imm[i32]' in 'for' operators", "Cannot take more than one parameter in 'for' operators".
- `in` with `self`, `mut self` or `own self` and no other parameters hands out a cursor: "Cannot take parameters in 'in' operators".
- `?` unwraps a value or returns early from the function that uses it. It takes `own self` and nothing else, needs an expression body when it has a result, can't be generic and can't be required by a trait: "'?' operators must have an expression body"; see [`?`](question.md).
- `new: op` declares a [constructor](new.md), `drop: op` a [destructor](drop.md), and `as: op` and `new: op(self)` [conversions](as.md).

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Vector: rec
{
	x: i32
	y: i32

	+: op(a: Vector, b: Vector) -> Vector => Vector(a.x + b.x, a.y + b.y)
	*: op(v: Vector, scale: i32) -> Vector => Vector(v.x * scale, v.y * scale)
	-: op(self) -> Vector => Vector(-self.x, -self.y)
	==: op(a: Vector, b: Vector) -> bool => a.x == b.x && a.y == b.y

	+=: op(mut self, other: Vector)
	{
		self.x += other.x
		self.y += other.y
	}
}

Countdown: rec
{
	left: i32

	for: op(mut self, item: ptr[i32]) -> bool
	{
		if self.left == 0
			ret false

		self.left -= 1
		*item = self.left
		ret true
	}
}

main: fun
{
	var v = Vector(1, 2) + Vector(3, 4)
	v += Vector(1, 1)
	val w = -v * 2
	printf("%d %d %d %d %d\n", v.x, v.y, w.x, w.y, i32(v == Vector(5, 7)))
	for n in Countdown(2)
		printf("%d\n", n)
}
```

```output
5 7 -10 -14 1
1
0
```

```celvi error
~ mod example
~
Point: rec
{
	x: i32

	+: op(a: i32, b: i32) -> i32 => a + b
	-: op(mut self) -> Point => self
	!: op(self) -> Point => self
	+=: op(self, other: Point) => ret
}
~
~ main: fun
~ {
~ }
```

```errors
'+' operators need a 'Point' parameter
Cannot take 'mut self' in '-' operators
Cannot declare '!' operators
Cannot take 'self' in '+=' operators
```

## See also

- [Operators](../operators.md) in the guide
- [Indexers](../operators.md#indexers), [Custom `for` loops](../operators.md#custom-for-loops) and [the `?` operator](../operators.md#the-operator) in the guide
- [Operators and precedence](operators.md)
- [`new`](new.md), [`drop`](drop.md), [`as`](as.md), [`fun`](fun.md)
