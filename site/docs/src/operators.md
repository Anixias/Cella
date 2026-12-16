# Operators

Records, enums and unions can declare their own operators. An operator member is a function written with `op` and named by its symbol, and `a + b` on that type calls it. The same form declares indexers (`v[i]`), the dereference operator (`*p`) and the operators that let `for` walk a type.

## Declaring an operator

A binary operator is a static member that takes both operands as parameters:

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
	x: f64
	y: f64

	+: op(a: Vector, b: Vector) -> Vector => Vector(a.x + b.x, a.y + b.y)
	-: op(a: Vector, b: Vector) -> Vector => Vector(a.x - b.x, a.y - b.y)
}

main: fun
{
	val a = Vector(1.0, 2.0)
	val b = Vector(3.0, 5.0)
	val sum = a + b
	val difference = b - a
	printf("%.1f %.1f\n", sum.x, sum.y)
	printf("%.1f %.1f\n", difference.x, difference.y)
}
```

```output
4.0 7.0
2.0 3.0
```

The member's name is the operator, followed by a colon and `op`. The body is a block or `=>` and an expression, as for any function. Operators keep the precedence and associativity of the built-in ones (see [Operators and precedence](language/operators.md#precedence)).

## Binary operators

These binary operators can be declared:

| Kind | Operators |
| --- | --- |
| Arithmetic | `+` `-` `*` `/` `%` |
| Wrapping | `+%` `-%` `*%` |
| Bitwise | `&` `\|` `^` |
| Shifts and rotations | `<<` `>>` `<<<` `>>>` |
| Comparisons | `==` `!=` `<` `<=` `>` `>=` |

A binary operator takes exactly two parameters, and at least one of them must have the declaring type. The other can be any type, and either one can come first, so a type can declare both `v * 2.0` and `2.0 * v`:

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
	x: f64
	y: f64

	*: op(v: Vector, scale: f64) -> Vector => Vector(v.x * scale, v.y * scale)
	*: op(scale: f64, v: Vector) -> Vector => Vector(v.x * scale, v.y * scale)
	==: op(a: Vector, b: Vector) -> bool => a.x == b.x && a.y == b.y
}

main: fun
{
	val v = Vector(1.0, 2.0)
	val right = v * 3.0
	val left = 3.0 * v
	val literal = v * 3
	printf("%.1f %.1f\n", right.x, right.y)
	printf("%d %d\n", i32(right == left), i32(left == literal))
}
```

```output
3.0 6.0
1 1
```

The literal `3` in `v * 3` becomes an `f64`, the type the parameter asks for, as a literal does for any call.

The rules on the parameters:

```celvi error
~ mod example
~
Point: rec
{
	x: i32

	+: op(a: i32, b: i32) -> i32 => a + b
	/: op(self, other: Point) -> Point => other
	!=: op(a: Point) -> bool => true
}

main: fun
{
}
```

```errors
'+' operators need a 'Point' parameter
Cannot take 'self' in '/' operators
'!=' operators need two parameters
```

Declared comparisons chain like the built-in ones, so `a < b < c` means `a < b && b < c`, with `b` evaluated once:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Version: rec
{
	major: i32
	minor: i32

	<: op(a: Version, b: Version) -> bool => a.major < b.major || a.major == b.major && a.minor < b.minor
}

main: fun
{
	val low = Version(1, 2)
	val mid = Version(1, 10)
	val high = Version(2, 0)
	printf("%d %d\n", i32(low < mid < high), i32(mid < low < high))
}
```

```output
1 0
```

## Unary operators

`-`, `+` and `~` take one operand, which the operator receives as `self`:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Flags: rec
{
	bits: u8

	~: op(self) -> Flags => Flags(~self.bits)
	-: op(self) -> Flags => Flags(0)
	-: op(a: Flags, b: Flags) -> Flags => Flags(a.bits & ~b.bits)
}

main: fun
{
	val f = Flags(0b1010)
	printf("%u %u %u\n", (~f).bits, (-f).bits, (f - Flags(0b0010)).bits)
}
```

```output
245 0 8
```

`-` and `+` can be declared both ways: with `self` as unary operators and with two parameters as binary ones. `~` is only unary. The receiver is `self`, or `own self` to take the operand over, but not `mut self`: a unary operator gives a new value and leaves its operand as it was.

Some operators can't be declared at all: `!`, `&&`, `||`, `=` and `.`.

```celvi error
~ mod example
~
Point: rec
{
	x: i32

	~: op(a: Point, b: Point) -> Point => a
	-: op(mut self) -> Point => self
	!: op(self) -> Point => self
}

main: fun
{
}
```

```errors
Cannot declare '~' operators without 'self'
Cannot take 'mut self' in '-' operators
Cannot declare '!' operators
```

## Compound assignment

A compound assignment such as `+=` changes its left side in place. It takes `mut self` and one parameter, and returns nothing:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Score: rec
{
	points: i32
	bonus: i32

	+=: op(mut self, points: i32)
	{
		self.points += points
		if points >= 10
			self.bonus += 1
	}
}

main: fun
{
	var score = Score(0, 0)
	score += 5
	score += 12
	printf("%d %d\n", score.points, score.bonus)
}
```

```output
17 1
```

Every compound form of the binary operators can be declared: `+=`, `-=`, `*=`, `/=`, `%=`, `+%=`, `-%=`, `*%=`, `&=`, `|=`, `^=`, `<<=`, `>>=`, `<<<=` and `>>>=`. The operator changes its left side, so that side must be something that can change, such as a `var`:

```celvi error
~ mod example
~
Score: rec
{
	points: i32

	+=: op(mut self, points: i32) => self.points += points
	-=: op(self, points: i32) => ret
	*=: op(mut self) => ret
	/=: op(mut self, divisor: i32) -> Score => self
}

main: fun
{
	val score = Score(0)
	score += 5
}
```

```errors
Cannot take 'self' in '-=' operators
'*=' operators need one parameter
Cannot return values from '/=' operators
Cannot modify values
```

## Nothing is derived

Each operator stands alone. Declaring `+` doesn't give `+=`, `==` doesn't give `!=`, and `<` doesn't give `>`, `<=` or `>=`. Each one a type supports has to be declared:

```celvi error
~ mod example
~
Point: rec
{
	x: i32

	+: op(a: Point, b: Point) -> Point => Point(a.x + b.x)
	==: op(a: Point, b: Point) -> bool => a.x == b.x
	<: op(a: Point, b: Point) -> bool => a.x < b.x
}

main: fun
{
	var a = Point(1)
	a += Point(2)
	val different = a != Point(3)
	val greater = a > Point(0)
}
```

```errors
No operation defined for '+=' between 'Point' and 'Point'
No operation defined for '!=' between 'Point' and 'Point'
No operation defined for '>' between 'Point' and 'Point'
```

A record has no operators of its own, not even `==`. An enum whose cases have no payloads compares with `==` and `!=` already, and declaring either is an error ("Operator '==' between 'Color' and 'Color' is built in"), as is declaring any operator that a built-in type already has for the same operands. An enum with payloads has neither until it declares them. Enums declare operators the same way records do:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Shape: enum
{
	rect(width: i32, height: i32)
	square(side: i32)

	==: op(a: Shape, b: Shape) -> bool => area(a) == area(b)
	!=: op(a: Shape, b: Shape) -> bool => area(a) != area(b)
}

area: fun(shape: Shape) -> i32 => match shape
{
	rect(val w, val h) => w * h
	square(val side) => side * side
}

main: fun
{
	val a = Shape.rect(2, 8)
	val b = Shape.square(6)
	val c = Shape.square(4)
	printf("%d %d\n", i32(a == c), i32(a != b))
}
```

```output
1 1
```

## Operands aren't moved

An operator's parameters look like any others, but they work like a method's `self`: each one stands for the operand itself, which the operator can read and can't change or move. So `a + b` never uses up `a` or `b`, even for a type that can't be copied, and no `@` is written:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Text: own rec
{
	id: i32

	+: op(a: Text, b: Text) -> Text => Text(a.id * 10 + b.id)
	-: op(a: Text, b: Text) -> Text => Text(a.id - b.id)

	drop: op
	{
		printf("drop %d\n", self.id)
	}
}

main: fun
{
	val a = Text(1)
	val b = Text(2)
	val c = a + b
	val d = c - b
	printf("result %d\n", d.id)
}
```

```output
result 10
drop 10
drop 12
drop 2
drop 1
```

All four values are destroyed at the end of `main`. Inside the operator, assigning to an operand is the error "Cannot reassign read-only parameters", and moving one is "Cannot move read-only parameters".

An operator is chosen by the types of its operands. A pointer is a type of its own, so with `p` and `q` pointing to `Text` values, `p == q` compares the two addresses, and `*p == *q` calls `Text`'s `==`.

## Calling an operator through its type

`Type.op(...)` calls an operator like a static function. The operands are the arguments, receiver first, written without `@`, as they are around the operator:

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

	-: op(self) -> Point => Point(-self.x)
	-: op(a: Point, b: Point) -> Point => Point(a.x - b.x)

	+=: op(mut self, other: Point)
	{
		self.x += other.x
	}
}

main: fun
{
	var p = Point(3)
	val negated = Point.-(p)
	val difference = Point.-(p, Point(1))
	Point.+=(p, Point(10))
	printf("%d %d %d\n", negated.x, difference.x, p.x)
}
```

```output
-3 2 13
```

Built-in types work the same way, so `i32.+(1, 2)` adds two `i32`s and `f64.*(1.5, 2.0)` multiplies two `f64`s:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
main: fun
{
	val small: i8 = 100
	var total = 7
	i32.+=(total, 3)
	printf("%d %d %d %.1f\n", i32.+(1, 2), i32.+(small, small), total, f64.*(1.5, 2.0))
}
```

```output
3 200 10 3.0
```

`i32.+(small, small)` converts both `i8`s to `i32` first, so the sum doesn't overflow. An operator can't be called through a value:

```celvi error
~ mod example
~
Point: rec
{
	x: i32

	-: op(self) -> Point => Point(-self.x)
}

main: fun
{
	val p = Point(1)
	val negated = p.-()
}
```

```errors
Cannot call '-' through a value
```

## Ambiguous operators

Both operand types can declare an operator for the same pair. Using it is then an error, because neither declaration wins:

```celvi error
~ mod example
~
Matrix: rec
{
	scale: i32

	*: op(m: Matrix, v: Vector) -> Vector => Vector(v.x * m.scale)
}

Vector: rec
{
	x: i32

	*: op(m: Matrix, v: Vector) -> Vector => Vector(v.x * m.scale + 1)
}

main: fun
{
	val product = Matrix(3) * Vector(5)
}
```

```errors
Operation '*' between 'Matrix' and 'Vector' is ambiguous
```

Calling the operator through one of the types picks its declaration:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ Matrix: rec
~ {
~ 	scale: i32
~
~ 	*: op(m: Matrix, v: Vector) -> Vector => Vector(v.x * m.scale)
~ }
~
~ Vector: rec
~ {
~ 	x: i32
~
~ 	*: op(m: Matrix, v: Vector) -> Vector => Vector(v.x * m.scale + 1)
~ }
~
main: fun
{
	val a = Matrix.*(Matrix(3), Vector(5))
	val b = Vector.*(Matrix(3), Vector(5))
	printf("%d %d\n", a.x, b.x)
}
```

```output
15 16
```

Two declarations in the same type with the same parameter types conflict, and both are reported:

```celvi error
~ mod example
~
Point: rec
{
	x: i32

	<: op(a: Point, b: Point) -> bool => a.x < b.x
	<: op(a: Point, b: Point) -> bool => a.x > b.x
}

main: fun
{
}
```

```errors
'Point.<' is declared more than once with the same signature
'Point.<' is declared more than once with the same signature
```

## Visibility

An operator is visible wherever its type is. `pvt` limits it to the type's own members, like any other member (see [Methods and properties](methods.md)):

```celvi error
~ mod example
~
Point: rec
{
	x: i32

	*: pvt op(a: Point, b: Point) -> Point => Point(a.x * b.x)

	square: fun(self) -> Point => self * self
}

main: fun
{
	val p = Point(3)
	val squared = p.square()
	val product = p * p
}
```

```errors
'*' is private to its type
```

## Generic operators

An operator can have type parameters, written after its symbol. They must be inferable from the operands:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Box[T]: rec
{
	value: T
}

Counter: rec
{
	n: i32

	+[T: copy]: op(a: Counter, b: Box[T]) -> Counter => Counter(a.n + 1)
}

main: fun
{
	val c = Counter(0) + Box(2.5) + Box('x')
	printf("%d\n", c.n)
}
```

```output
2
```

A type parameter that only appears in the result can't be inferred, since an operator use has no place to write type arguments:

```celvi error
~ mod example
~
Counter: rec
{
	n: i32

	+[T: copy]: op(a: Counter, b: Counter) -> T => undef[T]
}

main: fun
{
}
```

```errors
Cannot infer 'T' from the operands of '+'
```

Generics are covered in [Generics](generics.md).

## Indexers

An indexer makes `value[i]` work on a type. It's an operator named `[]` that returns a pointer to the element, and it usually comes as a pair: one with `self` for reading, and one with `mut self` for writing.

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Scores: rec
{
	values: array[i32, 3]

	[]: op(self, i: usize) -> imm[i32] => @self.values[i]
	[]: op(mut self, i: usize) -> ptr[i32] => @self.values[i]
}

addTen: fun(value: ptr[i32])
{
	*value += 10
}

main: fun
{
	var scores = Scores([0, 0, 0])
	scores[0] = 5
	scores[1] = scores[0] * 2
	scores[2] += 7
	addTen(@scores[2])
	printf("%d %d %d\n", scores[0], scores[1], scores[2])
}
```

```output
5 10 17
```

The read-only indexer returns an `imm[T]` and the writable one a `ptr[T]` ([Pointers](pointers.md)). `scores[i]` stands for the place the pointer points to, so no `*` is written, and it works like an array element: it can be read, assigned, changed with `+=`, passed on as `@scores[i]`, and used with `.` to reach the element's fields and methods.

### Which indexer a use picks

The compiler picks the indexer from how the element is used. Reading the element or calling a method on it that doesn't change it uses the `self` indexer. Assigning to it, changing it with a compound assignment, assigning to one of its fields or calling a `mut self` method on it uses the `mut self` indexer. So does taking its address with `@`, when the value being indexed can change:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Logged: rec
{
	values: array[i32, 2]

	[]: op(self, i: usize) -> imm[i32]
	{
		printf("read ")
		ret @self.values[i]
	}

	[]: op(mut self, i: usize) -> ptr[i32]
	{
		printf("write ")
		ret @self.values[i]
	}
}

main: fun
{
	var logged = Logged([1, 2])
	val a = logged[0]
	logged[0] = 3
	logged[1] += 4
	val b = logged[1]
	printf("\n%d %d\n", a, b)
}
```

```output
read write write read 
1 6
```

A type with only a writable indexer uses it for reads too, as long as the value is writable. A type with only a read-only one can't have its elements changed:

```celvi error
~ mod example
~
Readings: rec
{
	values: array[i32, 2]

	[]: op(self, i: usize) -> imm[i32] => @self.values[i]
}

Slots: rec
{
	values: array[i32, 2]

	[]: op(mut self, i: usize) -> ptr[i32] => @self.values[i]
}

main: fun
{
	var readings = Readings([1, 2])
	readings[0] = 5
	val slots = Slots([1, 2])
	val first = slots[0]
}
```

```errors
Cannot write through read-only pointers
'Slots' has no read-only '[]'
```

When the writable indexer is `pvt`, the elements are read-only outside the type, while the type's own members can still write them:

```celvi error
~ mod example
~
Scores: rec
{
	values: array[i32, 3]

	[]: op(self, i: usize) -> imm[i32] => @self.values[i]
	[]: pvt op(mut self, i: usize) -> ptr[i32] => @self.values[i]

	reset: fun(mut self, i: usize)
	{
		self[i] = 0
	}
}

main: fun
{
	var scores = Scores([4, 5, 6])
	scores.reset(1)
	scores[0] = 9
}
```

```errors
'[]' is read-only outside its type
```

### Elements that aren't stored

Both indexers return pointers, so `v[i]` is always an element in memory, like an array's: it can be read, assigned and passed on with `@`, whatever its type. An element that's worked out rather than stored, such as a single bit, is read with a method instead:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Bits: rec
{
	word: u64

	get: fun(self, i: usize) -> bool => ((self.word >> u64(i)) & 1) != 0
}

main: fun
{
	val bits = Bits(0b1010)
	printf("%d %d %d %d\n", i32(bits.get(0)), i32(bits.get(1)), i32(bits.get(2)), i32(bits.get(3)))
}
```

```output
0 1 0 1
```

An indexer that returns the value itself is an error:

```celvi error
~ mod example
~
Bits: rec
{
	word: u64

	[]: op(self, i: usize) -> bool => ((self.word >> u64(i)) & 1) != 0
}
~
~ main: fun
~ {
~ }
```

```errors
Cannot return 'bool' from '[]' with 'self'
```

### Several parameters

An indexer takes any number of parameters of any type, so `m[row, column]` and `table[color]` work:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Matrix: rec
{
	cells: array[f64, 4]

	[]: op(self, row: usize, column: usize) -> imm[f64] => @self.cells[row * 2 + column]
	[]: op(mut self, row: usize, column: usize) -> ptr[f64] => @self.cells[row * 2 + column]
}

Color: enum
{
	red
	green
	blue
}

Table: rec
{
	values: array[i32, 3]

	[]: op(self, color: Color) -> imm[i32] => @self.values[usize(color)]
	[]: op(mut self, color: Color) -> ptr[i32] => @self.values[usize(color)]
}

main: fun
{
	var m = Matrix([1.0, 2.0, 3.0, 4.0])
	m[1, 0] = 7.5
	m[0, 1] *= 3.0
	printf("%.1f %.1f %.1f %.1f\n", m[0, 0], m[0, 1], m[1, 0], m[1, 1])

	var table = Table([0, 0, 0])
	table[green] = 4
	table[Color.blue] += 2
	printf("%d %d %d\n", table[red], table[green], table[blue])
}
```

```output
1.0 6.0 7.5 4.0
0 4 2
```

A bare case name like `green` works as an index because the parameter expects a `Color`.

### Indexer rules

An indexer needs a receiver and at least one parameter. A type has at most one indexer with `self` and one with `mut self`, and the two must take the same parameters and give the same element type. The one with `mut self` returns a `ptr[T]`. The one with `self` returns an `imm[T]`, or a `ptr[T]` when the elements aren't part of the value itself, as in a window onto an array that lives elsewhere:

```celvi error
~ mod example
~
Grid: rec
{
	cells: array[i32, 4]

	[]: op(self, i: usize) -> imm[i32] => @self.cells[i]
	[]: op(self, row: usize, column: usize) -> imm[i32] => @self.cells[row * 2 + column]
}

Mixed: rec
{
	cells: array[i32, 4]

	[]: op(self, i: usize) -> imm[i32] => @self.cells[i]
	[]: op(mut self, i: isize) -> ptr[i32] => @self.cells[0]
}

Wrong: rec
{
	cells: array[i32, 4]

	[]: op(mut self, i: usize) -> i32 => self.cells[i]
	[]: op(i: usize) -> i32 => 0
}

main: fun
{
}
```

```errors
'[]' with 'self' is declared more than once in 'Grid'
'[]' with 'self' is declared more than once in 'Grid'
Cannot declare '[]' operators with different parameters
Cannot declare '[]' operators with different parameters
Cannot return 'i32' from '[]' with 'mut self'
Cannot declare '[]' operators without 'self'
```

Indexing with the wrong number of arguments says how many the type takes:

```celvi error
~ mod example
~
Grid: rec
{
	cells: array[i32, 4]

	[]: op(self, row: usize, column: usize) -> imm[i32] => @self.cells[row * 2 + column]
}

main: fun
{
	val grid = Grid([1, 2, 3, 4])
	val cell = grid[1]
}
```

```errors
Indexing 'Grid' takes 2 arguments
```

## The dereference operator

A type that holds a pointer to a value can make `*` reach that value. The operator is `*` with a receiver and no parameters. Like indexers, it comes as a read-only form with `self` returning `imm[T]` and a writable form with `mut self` returning `ptr[T]`:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ 	malloc: fun(size: usize) -> ptr
~ 	free: fun(memory: ptr)
~ }
~
Enemy: rec
{
	health: i32

	hit: fun(mut self, damage: i32) => self.health -= damage
}

EnemyBox: own rec
{
	pointer: req ptr[Enemy]

	new: op(enemy: Enemy)
	{
		self.pointer = ptr[Enemy](malloc(sizeOf(Enemy)))
		*self.pointer = enemy
	}

	*: op(self) -> imm[Enemy] => self.pointer
	*: op(mut self) -> ptr[Enemy] => self.pointer

	drop: op
	{
		free(self.pointer)
	}
}

main: fun
{
	var boxed = EnemyBox(Enemy(30))
	printf("%d\n", (*boxed).health)
	*boxed = Enemy(50)
	(*boxed).hit(5)
	printf("%d\n", (*boxed).health)
}
```

```output
30
45
```

The use picks the form the same way as for indexers: reads take the `self` one, and writes and `mut self` calls take the `mut self` one. A read-only `*` can also return its target by value, as in `*: op(self) -> i32`, or a `ptr[T]` when the target isn't part of the value.

### `.` looks through `*`

`.` on a value whose type declares `*` reaches the target's members, so `boxed.health` means `(*boxed).health`:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ 	malloc: fun(size: usize) -> ptr
~ 	free: fun(memory: ptr)
~ }
~
Enemy: rec
{
	health: i32

	hit: fun(mut self, damage: i32) => self.health -= damage

	describe: fun(self) => printf("enemy %d\n", self.health)
}

EnemyBox: own rec
{
	pointer: req ptr[Enemy]

	new: op(enemy: Enemy)
	{
		self.pointer = ptr[Enemy](malloc(sizeOf(Enemy)))
		*self.pointer = enemy
	}

	*: op(self) -> imm[Enemy] => self.pointer
	*: op(mut self) -> ptr[Enemy] => self.pointer

	describe: fun(self) => printf("box\n")

	drop: op
	{
		free(self.pointer)
	}
}

main: fun
{
	var boxed = EnemyBox(Enemy(30))
	boxed.hit(5)
	boxed.health += 1
	printf("%d\n", boxed.health)
	boxed.describe()
	(*boxed).describe()
}
```

```output
26
box
enemy 26
```

The type's own members come first: `boxed.describe()` calls `EnemyBox.describe`, and `(*boxed).describe()` reaches the one on `Enemy`. `.` looks through one level only. If the target also declares `*`, its members are reached with `(*outer).field`, not `outer.field`.

### Dereference rules

`*` takes a receiver and no other parameters, and returns a pointer, like an indexer: "Cannot return 'i32' from '*' with 'self'". A type has at most one form of each kind, and both must give the same target type:

```celvi error
~ mod example
~
Holder: rec
{
	pointer: req ptr[i32]
	count: i64

	*: op(self, index: i32) -> imm[i32] => self.pointer
}

Mixed: rec
{
	pointer: req ptr[i32]
	count: i64

	*: op(self) -> imm[i32] => self.pointer
	*: op(mut self) -> ptr[i64] => @self.count
}

main: fun
{
}
```

```errors
Cannot take parameters in '*' operators with 'self'
Cannot declare '*' operators with different target types
Cannot declare '*' operators with different target types
```

## Custom `for` loops

`for` walks integer ranges and arrays on its own (see [Control flow](control-flow.md) and [Arrays](arrays.md)). Any other type takes part through the `for` operator, and a type that has one is a *cursor*. Before each pass, the loop calls `for`; when it returns `true`, the loop runs the body with the next element, and when it returns `false`, the loop ends.

A cursor hands out its elements in one of two ways. One that produces values, computed or taken over, fills each one in: `for: op(mut self, item: ptr[T]) -> bool` writes the next value into `item` and returns `true`, or returns `false` without writing anything:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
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

main: fun
{
	for x in Countdown(3)
		printf("%d ", x)

	printf("\n")
}
```

```output
2 1 0 
```

The loop owns each value. It's dropped at the end of its pass unless the body moves it, and `for @x` points at it. When the type has a destructor, the cursor writes it with `own *item = value`, since the slot holds nothing yet.

A cursor over elements that are stored somewhere, such as in a collection, uses `for: op(mut self) -> bool` and `*` instead: `for` moves to the next element, `*` returns a pointer to it, and the loop reads it in place, as [Collections](#collections) shows. `break`, `cont` and `ret` work as in any loop.

### Stepping a cursor in place

A cursor in a variable is copied into the loop, like an argument, so the variable doesn't change. Looping over a pointer to it, as in `for x in @c`, steps the variable itself, so a loop that stops early leaves it where it stopped, and a second loop carries on from there:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ Countdown: rec
~ {
~ 	left: i32
~
~ 	for: op(mut self, item: ptr[i32]) -> bool
~ 	{
~ 		if self.left == 0
~ 			ret false
~
~ 		self.left -= 1
~ 		*item = self.left
~ 		ret true
~ 	}
~ }
~
main: fun
{
	var c = Countdown(6)
	for x in c
		printf("%d ", x)

	printf("| left %d\n", c.left)

	for x in @c
	{
		if x == 3
			break
	}

	printf("left %d\n", c.left)

	for x in @c
		printf("%d ", x)

	printf("| left %d\n", c.left)
}
```

```output
5 4 3 2 1 0 | left 6
left 3
2 1 0 | left 0
```

A cursor that can't be copied moves into `for x in c`, and can't be used after the loop.

### Collections

A collection hands out a cursor through `in`. `in: op(self) -> Cursor` makes the cursor for loops that read, and a second one with `mut self` makes a cursor for loops that can change the elements. The difference is in what the cursor's `*` returns. Here one gives `imm[i32]` and the other `ptr[i32]`:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Bag: rec
{
	items: array[i32, 4]
	count: usize

	in: op(self) -> BagCursor => BagCursor(@self.items[0], self.count, 0)
	in: op(mut self) -> BagEditor => BagEditor(@self.items[0], self.count, 0)
}

BagCursor: rec
{
	items: imm[i32]
	count: usize
	next: usize

	for: op(mut self) -> bool
	{
		self.next += 1
		ret self.next <= self.count
	}

	*: op(self) -> imm[i32] => self.items + self.next - 1
}

BagEditor: rec
{
	items: ptr[i32]
	count: usize
	next: usize

	for: op(mut self) -> bool
	{
		self.next += 1
		ret self.next <= self.count
	}

	*: op(self) -> ptr[i32] => self.items + self.next - 1
}

main: fun
{
	var bag = Bag([1, 2, 3, 4], 3)
	for @x in bag
		*x += 10

	for x in bag
		printf("%d ", x)

	printf("\n")
}
```

```output
11 12 13 
```

A collection that can change uses the `mut self` form, and any other the `self` form. As in a loop over an array, `for x in bag` gives each element as a value, which needs a type that copies, and `for @x in bag` gives a pointer to it. A cursor that points into its collection is an ordinary record with a pointer in it, so nothing stops the loop's body from changing the collection underneath it.

A collection of elements that can't be copied can give them away, with a third form, `in: op(own self)`. `for x in bag` then moves the whole collection into the loop, and its cursor hands each element over with the value form of `for`, so each `x` is owned by its pass. `for @x in bag` still uses the other two.

### When a loop ends

The cursor lives until the loop ends, however it ends, and is dropped then. A cursor with a destructor finds out that the loop is over, which a collection can use to check, for example, that it wasn't changed during the loop:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Countdown: own rec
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

	drop: op
	{
		printf("[done %d]", self.left)
	}
}

find: fun(target: i32) -> i32
{
	for x in Countdown(10)
	{
		if x == target
			ret x * 2
	}

	ret -1
}

main: fun
{
	for x in Countdown(5)
	{
		if x == 3
			cont

		if x == 1
			break

		printf("%d ", x)
	}

	printf("\n")
	val found = find(4)
	printf(" %d\n", found)
}
```

```output
4 2 [done 1]
[done 4] 8
```

### Loop operator rules

`in` takes a receiver, which can be `self`, `mut self` or `own self`, and no other parameters, and returns a cursor. `for` takes `mut self`, plus a `ptr` to the item in the value form, and returns `bool`. A type declares each form once:

```celvi error
~ mod example
~
Steps: rec
{
	left: i32

	for: op(self) -> bool => true
	for: op(mut self, n: i32) -> bool => true
	for: op(mut self) -> i32 => 1
}

Sources: rec
{
	x: i32

	in: op(self, extra: i32) -> Steps => Steps(extra)
}

main: fun
{
}
```

```errors
Cannot take 'self' in 'for' operators
Cannot take 'i32' in 'for' operators
Cannot return 'i32' from 'for' operators
Cannot take parameters in 'in' operators
```

## The `?` operator

Postfix `?` unwraps a value or leaves the function early. A type declares it as `?: op(own self) -> T` with an expression body, or as `?: op(own self)` with no result. When a function writes `x?`, the body runs in that function: its value becomes the value of `x?`, and a `ret` in the body returns from the function that wrote `x?`.

The usual use is a result type that holds either a value or an error. `?` gives the value, or returns the error to the caller:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Result[T, E]: enum
{
	ok(value: T)
	err(error: E)

	?: op(own self) -> T => match self
	{
		ok(val value) => value
		err(val error) => ret Result.err(error)
	}
}

parse: fun(n: i32) -> Result[i32, i32]
{
	if n < 0
		ret Result.err(n)

	ret Result.ok(n * 2)
}

sumTwo: fun(a: i32, b: i32) -> Result[i32, i32]
{
	val total = parse(a)? + parse(b)?
	ret Result.ok(total)
}

show: fun(result: Result[i32, i32])
{
	match result
	{
		ok(val value) => printf("ok %d\n", value)
		err(val error) => printf("error %d\n", error)
	}
}

main: fun
{
	show(sumTwo(1, 2))
	show(sumTwo(-1, 2))
	show(sumTwo(1, -5))
}
```

```output
ok 6
error -1
error -5
```

In `sumTwo(-1, 2)`, `parse(-1)?` runs the `err` arm, which returns `Result.err(-1)` from `sumTwo`; `parse(2)` never runs.

The function that uses `?` must be able to return what the body returns. Using it in a function with another result type, with no result, or that never returns is an error, and so is `?` on a type that doesn't declare it:

```celvi error
~ mod example
~
~ Result[T, E]: enum
~ {
~ 	ok(value: T)
~ 	err(error: E)
~
~ 	?: op(own self) -> T => match self
~ 	{
~ 		ok(val value) => value
~ 		err(val error) => ret Result.err(error)
~ 	}
~ }
~
parse: fun(n: i32) -> Result[i32, i32] => Result.ok(n)

plain: fun -> i32 => parse(1)?

nothing: fun
{
	val x = parse(1)?
}

number: fun -> i32
{
	val x = 5
	ret x?
}

main: fun
{
}
```

```errors
Cannot use '?' on 'Result[i32, i32]' in 'plain'
Cannot use '?' on 'Result[i32, i32]' in 'nothing'
Cannot use '?' on 'i32'
```

A `?` operator with no result suits operations that either succeed with nothing to give back or fail. It can have a block body, and `x?` is then a statement:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Status[E]: enum
{
	done
	failed(error: E)

	?: op(own self)
	{
		if self is failed(val error)
			ret failed(error)
	}
}

flush: fun(fail: bool) -> Status[i32]
{
	if fail
		ret failed(5)

	ret done
}

save: fun(first: bool, second: bool) -> Status[i32]
{
	flush(first)?
	flush(second)?
	ret done
}

show: fun(status: Status[i32])
{
	match status
	{
		done => printf("done\n")
		failed(val error) => printf("failed %d\n", error)
	}
}

main: fun
{
	show(save(false, false))
	show(save(false, true))
}
```

```output
done
failed 5
```

Since there's no result, using such a `?` as a value is an error:

```celvi error
~ mod example
~
~ Status[E]: enum
~ {
~ 	done
~ 	failed(error: E)
~
~ 	?: op(own self)
~ 	{
~ 		if self is failed(val error)
~ 			ret failed(error)
~ 	}
~ }
~
flush: fun -> Status[i32] => done

save: fun -> Status[i32]
{
	val result = flush()?
	ret done
}

main: fun
{
}
```

```errors
'flush()?' doesn't return a value
```

A `?` operator takes `own self`, since it unwraps the value, and nothing else, and can't be generic or required by a trait. One with a return type needs a `=>` body:

```celvi error
~ mod example
~
Copied: enum
{
	one

	?: op(self) -> i32 => 1
}

Block: enum
{
	one

	?: op(own self) -> i32
	{
		ret 1
	}
}

Fallible: trait
{
	?: op(own self) -> i32
}

main: fun
{
}
```

```errors
Cannot take 'self' in '?' operators
'?' operators must have an expression body
Cannot declare '?' operators in traits
```

## Operators in traits

A trait can require operators, indexers, `*` and `in` like any other member, and generic code can then use them on a type parameter. `?` is the exception. See [Traits](traits.md).
