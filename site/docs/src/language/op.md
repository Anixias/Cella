# `op`

`op` declares an operator as a member of a type. Expressions such as `a + b`, `v[i]`, `*p`, and `for x in v` then work on the type's values.

```celvi
~ mod example
~
~ use std.io.printLine
~
Vector: rec
{
	x: i32
	y: i32

	+: op(a: Vector, b: Vector) -> Vector => Vector(a.x + b.x, a.y + b.y)
	-: op(self) -> Vector => Vector(-self.x, -self.y)
}

main: fun
{
	val v = -(Vector(1, 2) + Vector(3, 4))
	printLine("{v.x} {v.y}")
}
```

```output
-4 -6
```

## Syntax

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

## Declaring operators

Operators are members of records, enums, and unions, declared in the type's body or in one of its `impl` blocks. The body is a block, or `=>` and an expression. A declared operator keeps the built-in one's precedence.

An operator can be `pvt` like other members, and constant as `const op`. Type parameters go after the symbol, as in `+[T]: op`, and must be inferable from the operands.

`new: op` declares a [constructor](new.md), and `drop: op` a [destructor](drop.md). `as: op` and `new: op(self)` declare [conversions](as.md).

## Operators that can be declared

| Operators | Parameters |
| --- | --- |
| Binary: `+` `-` `*` `/` `%`, `+%` `-%` `*%`, `&` `\|` `^`, `<<` `>>` `<<<` `>>>`, and `==` `!=` `<` `<=` `>` `>=` | Two, at least one of them of the declaring type, in either order. No `self`. |
| Unary: `-`, `+`, and `~` | `self` or `own self` as the operand. |
| Compound assignment: from `+=` to `>>>=` | `mut self` and one parameter. It returns nothing. |

`!`, `&&`, `||`, `=`, and `.` cannot be declared. Declared comparisons chain like built-in ones.

Each operator stands alone. `+` does not give `+=`, `==` does not give `!=`, and `<` does not give `>`.

Operands are read-only inside the operator and never moved, so `a + b` does not use up `a` or `b`.

```celvi
~ mod example
~
~ use std.io.printLine
~
Vector: rec
{
	x: i32
	y: i32

	*: op(v: Vector, scale: i32) -> Vector => Vector(v.x * scale, v.y * scale)
	==: op(a: Vector, b: Vector) -> bool => a.x == b.x && a.y == b.y

	+=: op(mut self, other: Vector)
	{
		self.x += other.x
		self.y += other.y
	}
}

main: fun
{
	var v = Vector(1, 2) * 3
	v += Vector(1, 1)
	printLine("{v.x} {v.y} {v == Vector(4, 7)}")
}
```

```output
4 7 true
```

## Conflicts and direct calls

An operator that a type already has for the same operand types cannot be declared again. Records have no built-in operators. Enums without payloads have `==` and `!=`.

Two operators with the same parameter types in one type are an error, reported at both. When both operand types declare the same operator, using it is ambiguous.

`Type.symbol(operands)` calls an operator like a static function, as in `Vector.+(a, b)` or `i32.+(1, 2)`, and picks between ambiguous ones. An operator cannot be called through a value.

## Indexers

`[]` is an indexer. It takes a receiver and at least one parameter, of any types. A type has at most one indexer with `self` and one with `mut self`, with the same parameters and element type.

The `mut self` indexer returns a `ptr[T]`. The `self` one returns an `imm[T]`, or a `ptr[T]` to elements outside the value. Either way, `v[i]` is the element the pointer points to. A computed element, one that is not stored anywhere, is a method instead.

```celvi
~ mod example
~
~ use std.io.printLine
~
Grid: rec
{
	cells: array[i32, 6]

	[]: op(self, row: usize, column: usize) -> imm[i32] => @self.cells[row * 3 + column]
	[]: op(mut self, row: usize, column: usize) -> ptr[i32] => @self.cells[row * 3 + column]
}

main: fun
{
	var grid = Grid()
	grid[1, 2] = 7
	grid[1, 2] += 1
	printLine("{grid[1, 2]} {grid[0, 0]}")
}
```

```output
8 0
```

## Dereferencing

`*` with a receiver and no parameters makes `*value` reach a target. It has a `self` form and a `mut self` form, which return pointers like an indexer's. `.` on the value looks through it to the target's members.

```celvi
~ mod example
~
~ use std.io.printLine
~
Point: rec { x: i32, y: i32 }

Handle: rec
{
	point: Point

	*: op(self) -> imm[Point] => @self.point
	*: op(mut self) -> ptr[Point] => @self.point
}

main: fun
{
	var handle = Handle(Point(1, 2))
	*handle = Point(3, 4)
	handle.y += 1
	printLine("{handle.x} {handle.y}")
}
```

```output
3 5
```

## `for` loops

A cursor is a type that [`for`](for.md) can walk. It has one of two forms.

`for: op(mut self) -> bool` moves to the next element and returns `false` at the end. `*` names the element, which the loop reads in place.

`for: op(mut self, item: ptr[T]) -> bool` produces each item as a value. It fills `item` and returns `true`, or returns `false` without filling it. When `T` has a destructor, it writes `own *item = value`, since the slot holds nothing yet. The loop owns each produced item and drops it at the end of the step unless the body moves it. `for @x` points at it.

`in` with `self`, `mut self`, or `own self` and no other parameters hands out a cursor.

```celvi
~ mod example
~
~ use std.io.printLine
~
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

Timer: rec
{
	seconds: i32

	in: op(self) -> Countdown => Countdown(self.seconds)
}

main: fun
{
	for n in Timer(3)
		printLine("{n}")
}
```

```output
2
1
0
```

## The `?` operator

`?` unwraps a value or returns early from the function that uses it, as [`?`](question.md) describes. It takes `own self` and nothing else, and needs an expression body when it has a result. It cannot be generic or required by a trait.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot declare operators outside types | An operator is declared outside a type. |
| '+' operators need a 'Point' parameter | No parameter of a binary operator has the declaring type. |
| '!=' operators need two parameters | A binary operator does not take two parameters. |
| Cannot take 'self' in '/' operators | A binary operator takes `self`. |
| Cannot declare '~' operators without 'self' | A unary operator has no `self`. |
| Cannot take 'mut self' in '-' operators | A unary operator takes `mut self`. |
| Cannot take 'self' in '-=' operators | A compound assignment takes `self` instead of `mut self`. |
| '*=' operators need one parameter | A compound assignment does not take exactly one parameter. |
| Cannot return values from '/=' operators | A compound assignment returns a value. |
| Cannot declare '!' operators | `!`, `&&`, `\|\|`, `=`, or `.` is declared. |
| No operation defined for '+=' between 'Point' and 'Point' | An operator is used that the types do not have. |
| Operator '==' between 'Color' and 'Color' is built in | A binary operator is declared that the operand types already have. |
| Operator '-' on 'i32' is built in | A unary operator is declared that the operand type already has. |
| Cannot reassign read-only parameters | An operand is assigned inside an operator. |
| 'Point.<' is declared more than once with the same signature | One type has two operators with the same parameter types. |
| Operation '*' between 'Matrix' and 'Vector' is ambiguous | Both operand types declare the operator. |
| Cannot call '-' through a value | An operator is called by name through a value. |
| Cannot infer 'T' from the operands of '+' | An operator's type parameter cannot be inferred from its operands. |
| '[]' with 'self' is declared more than once in 'Grid' | A type has two indexers with the same receiver. |
| Cannot declare '[]' operators with different parameters | The `self` and `mut self` indexers have different parameters. |
| Cannot return 'i32' from '[]' with 'mut self' | A `mut self` indexer does not return a `ptr[T]`. |
| Cannot return 'bool' from '[]' with 'self' | A `self` indexer returns a value instead of a pointer. |
| Cannot return 'i32' from '*' with 'self' | A `*` operator returns a value instead of a pointer. |
| Cannot take 'self' in 'for' operators | A `for` operator takes `self` instead of `mut self`. |
| Cannot take 'imm[i32]' in 'for' operators | A `for` operator's item is not a `ptr[T]`. |
| Cannot take more than one parameter in 'for' operators | A `for` operator takes more than one item. |
| Cannot take parameters in 'in' operators | An `in` operator takes parameters besides its receiver. |
| '?' operators must have an expression body | A `?` operator that has a result has a block body. |

## See also

- [Operators](../operators.md) in the guide
- [Indexers](../operators.md#indexers), [Custom `for` loops](../operators.md#custom-for-loops) and [the `?` operator](../operators.md#the-operator) in the guide
- [Operators and precedence](operators.md)
- [`new`](new.md), [`drop`](drop.md), [`as`](as.md), [`fun`](fun.md)
