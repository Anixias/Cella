# Trait objects

A trait object, written `dyn[Shape]`, is a value of some type that implements `Shape`, where the type is only known when the program runs. Calls on it look up the right member at run time. A trait object is always reached through a pointer. This chapter covers making those pointers, what can be called through them, testing which type one holds, and owning a trait object.

## From generics to trait objects

A function with a [trait bound](traits.md), like `report[T: Shape]`, is compiled once for each type it's called with, and each copy calls that type's members directly. That works when the type is known where the code is compiled. A trait object handles the other case: one compiled function that works on any `Shape`, whichever type it turns out to be.

A pointer to a `dyn[Shape]` holds two addresses: the value's, and that of a table of the value's `Shape` members. A call like `shape.area()` reads the table to find the member to call:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Shape: trait
{
	area: fun(self) -> f64
	name: fun(self) -> cstr
	scale: fun(mut self, factor: f64)
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => 3.14159 * self.radius * self.radius
	name: fun(self) -> cstr => "circle"
	scale: fun(mut self, factor: f64) => self.radius *= factor
}

Square: rec impl Shape
{
	side: f64

	area: fun(self) -> f64 => self.side * self.side
	name: fun(self) -> cstr => "square"
	scale: fun(mut self, factor: f64) => self.side *= factor
}

report: fun(shape: imm[dyn[Shape]])
{
	printf("%s %.2f\n", shape.name(), shape.area())
}

double: fun(shape: ptr[dyn[Shape]]) => shape.scale(2.0)

main: fun
{
	val circle = Circle(1.0)
	var square = Square(2.0)
	report(@circle)
	report(@square)
	double(@square)
	report(@square)
}
```

```output
circle 3.14
square 4.00
square 16.00
```

`report` and `double` are each compiled once. The two pointer types mean what they do for any other target ([Pointers](pointers.md)): `imm[dyn[Shape]]` only reads the value, and `ptr[dyn[Shape]]` can change it, so `double` changes `square` itself.

## Making a trait object

A pointer to a value converts to a pointer to a `dyn[Shape]` when the value's type implements `Shape`. It happens on its own wherever one is expected: in a call, a declaration with a type, a field, a result or an array. `imm[dyn[Shape]](p)` and `ptr[dyn[Shape]](p)` write the conversion out.

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Shape: trait
{
	area: fun(self) -> f64
	scale: fun(mut self, factor: f64)
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => self.radius * self.radius * 3.0
	scale: fun(mut self, factor: f64) => self.radius *= factor
}

Square: rec impl Shape
{
	side: f64

	area: fun(self) -> f64 => self.side * self.side
	scale: fun(mut self, factor: f64) => self.side *= factor
}

Scene: rec
{
	focus: imm[dyn[Shape]]
}

larger: fun(a: imm[dyn[Shape]], b: imm[dyn[Shape]]) -> imm[dyn[Shape]]
{
	if a.area() > b.area()
		ret a

	ret b
}

main: fun
{
	var circle = Circle(1.0)
	val square = Square(2.0)
	val grow: ptr[dyn[Shape]] = @circle
	grow.scale(2.0)
	val scene = Scene(@square)
	val shapes: array[imm[dyn[Shape]], 2] = [@circle, @square]
	printf("%.1f %.1f %.1f\n", scene.focus.area(), larger(@circle, @square).area(), shapes[0].area())
}
```

```output
4.0 12.0 12.0
```

These pointers follow the rules of all pointers. They can be null, they don't own the value, and nothing checks that it's still there.

Built-in types can implement traits too, and `@` works on a value that isn't stored, so a literal can become a trait object:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Show: trait
{
	show: fun(self)
}

i32: impl Show
{
	show: fun(self) => printf("<%d>", self)
}

cstr: impl Show
{
	show: fun(self) => printf("<%s>", self)
}

display: fun(value: imm[dyn[Show]]) => value.show()

main: fun
{
	display(@5)
	display(@(2 + 3))
	val text: cstr = "text"
	display(@text)
	printf("\n")
}
```

```output
<5><5><text>
```

A type that doesn't implement the trait doesn't convert. Neither does the value itself without `@`, and an `imm` pointer can't reach the members that change the value:

```celvi error
~ mod example
~
Shape: trait
{
	area: fun(self) -> f64
	scale: fun(mut self, factor: f64)
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => self.radius
	scale: fun(mut self, factor: f64) => self.radius *= factor
}

Point: rec
{
	x: f64
}

report: fun(shape: imm[dyn[Shape]]) -> f64 => shape.area()

shrink: fun(shape: imm[dyn[Shape]]) => shape.scale(0.5)

main: fun
{
	val point = Point(1.0)
	val circle = Circle(1.0)
	report(@point)
	report(circle)
}
```

```errors
Cannot write through read-only pointers
Cannot convert type 'imm[Point]' to 'imm[dyn[Shape]]'
Cannot convert type 'Circle' to 'imm[dyn[Shape]]'
```

## What can be called through one

Code can call the trait's methods and use its properties through a trait object, default bodies included. Some members can't go through the table: static functions, which have no value to look up; members that take or return `Self` in other places, since the type is unknown; generic methods, which have no single compiled copy; and members that take `own self`, since the pointer doesn't own the value:

```celvi error
~ mod example
~
Shape: trait
{
	area: fun(self) -> f64
	label: fun -> i32
	same: fun(self, other: Self) -> bool
	map[T]: fun(self, value: T) -> T
	take: fun(own self) -> i32
}

describe: fun(shape: imm[dyn[Shape]])
{
	shape.label()
	shape.same(*shape)
	shape.map(1)
	shape.take()
}
~
~ main: fun
~ {
~ }
```

```errors
Cannot use static functions through values
Cannot call 'same' through 'dyn[Shape]'
Cannot call 'map' through 'dyn[Shape]'
Cannot call 'take' through 'dyn[Shape]'
```

Members of a generic trait are called through `dyn[Write[i32]]` like any others:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Write[T]: trait
{
	write: fun(mut self, value: T)
}

Console: rec impl Write[i32]
{
	count: i32

	write: fun(mut self, value: i32)
	{
		printf("%d\n", value)
		self.count += 1
	}
}

emit: fun(out: ptr[dyn[Write[i32]]], value: i32) => out.write(value)

main: fun
{
	var console = Console(0)
	emit(@console, 4)
	emit(@console, 5)
	printf("%d\n", console.count)
}
```

```output
4
5
2
```

## Trait objects aren't values

A `dyn[Shape]` has no fixed size, since the value can be of any type. So it can't be stored, passed, returned, copied or put in an array on its own, only through a pointer. `*p` on a `ptr[dyn[Shape]]` is still useful for calls and for the type tests below, but not as a value. A pointer to a trait object can't be used in an `ext` signature either, since C has no such type:

```celvi error
~ mod example
~
Shape: trait
{
	area: fun(self) -> f64
}

Scene: rec
{
	focus: dyn[Shape]
}

ext
{
	show: fun(shape: ptr[dyn[Shape]])
}

describe: fun(shape: dyn[Shape]) -> f64 => shape.area()

copy: fun(shape: imm[dyn[Shape]])
{
	val kept = *shape
	val n = sizeOf(dyn[Shape])
}
~
~ main: fun
~ {
~ }
```

```errors
Cannot use 'dyn[Shape]' by value
Cannot use 'dyn[Shape]' in 'ext' signatures
Cannot use 'dyn[Shape]' by value
Cannot use 'dyn[Shape]' by value
Cannot use 'dyn[Shape]' by value
```

`sizeOf(*p)` and `alignOf(*p)` do work. They give the size and alignment of the value the pointer points to, read from the table when the program runs. Since that size isn't known before then, the pointer can't be indexed and has no arithmetic:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Shape: trait
{
	area: fun(self) -> f64
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => self.radius * self.radius * 3.0
}

Dot: rec impl Shape
{
	x: u8

	area: fun(self) -> f64 => 0.0
}

main: fun
{
	val circle = Circle(1.0)
	val dot = Dot(3)
	var p: imm[dyn[Shape]] = @circle
	printf("%.1f %zu %zu\n", p.area(), sizeOf(*p), alignOf(*p))
	p = @dot
	printf("%.1f %zu %zu\n", p.area(), sizeOf(*p), alignOf(*p))
}
```

```output
3.0 8 8
0.0 1 1
```

A generic function with a bound, like `measure[T: Shape]`, can pass a pointer to its `T` on as a trait object. The other way doesn't work: a `dyn[Shape]` can't be its `T`, since that would make `T` a type without a size:

```celvi error
~ mod example
~
Shape: trait
{
	area: fun(self) -> f64
}

describe: fun(shape: imm[dyn[Shape]]) -> f64 => shape.area()

erase[T: Shape]: fun(value: imm[T]) -> f64 => describe(value)

measure[T: Shape]: fun(value: imm[T]) -> f64 => value.area()

again: fun(shape: imm[dyn[Shape]]) -> f64 => measure(shape)
~
~ main: fun
~ {
~ }
```

```errors
Cannot use 'dyn[Shape]' by value
```

Two pointers to trait objects compare by the address of the value, like other pointers, and compare with `null`.

## Required traits

When a trait requires another, as `Shape: trait req Named` does, a `dyn[Shape]` reaches `Named`'s members too, and a pointer to one converts to a pointer to a `dyn[Named]`:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Named: trait
{
	name: fun(self) -> cstr
}

Shape: trait req Named
{
	area: fun(self) -> f64
	label: fun(self) => printf("%s %.1f\n", self.name(), self.area())
}

Circle: rec impl Shape
{
	radius: f64

	name: fun(self) -> cstr => "circle"
	area: fun(self) -> f64 => self.radius * self.radius * 3.0
}

greet: fun(item: imm[dyn[Named]]) => printf("hello, %s\n", item.name())

show: fun(shape: imm[dyn[Shape]])
{
	shape.label()
	greet(shape)
}

main: fun
{
	show(@Circle(1.0))
}
```

```output
circle 3.0
hello, circle
```

The conversion only goes that way. A `dyn[Named]` might hold a type that isn't a `Shape`, so it doesn't convert to a `dyn[Shape]`:

```celvi error
~ mod example
~
Named: trait
{
	name: fun(self) -> cstr
}

Shape: trait req Named
{
	area: fun(self) -> f64
}

narrow: fun(item: imm[dyn[Named]]) -> f64
{
	val shape: imm[dyn[Shape]] = item
	ret shape.area()
}
~
~ main: fun
~ {
~ }
```

```errors
Cannot convert type 'imm[dyn[Named]]' to 'imm[dyn[Shape]]'
```

To find out what type a trait object holds, test for the type itself, as the next section shows.

## Testing the type

`is` and `match` on `*shape` test which type a trait object holds. The test can look at fields as well, as `Circle(radius: > 10.0)` does, and can bind the value as that type. `Circle c` binds a read-only pointer to it, and `Circle @c` a pointer that can write when the trait object was reached through a `ptr`. A `match` on a trait object needs an `else` arm, since any number of types can implement the trait:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Shape: trait
{
	area: fun(self) -> f64
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => self.radius * self.radius * 3.0
}

Square: rec impl Shape
{
	side: f64

	area: fun(self) -> f64 => self.side * self.side
}

Triangle: rec impl Shape
{
	base: f64
	height: f64

	area: fun(self) -> f64 => self.base * self.height / 2.0
}

kind: fun(shape: imm[dyn[Shape]]) -> cstr => match *shape
{
	Circle(radius: > 10.0) => "big circle"
	Circle => "circle"
	Square => "square"
	else => "other"
}

describe: fun(shape: imm[dyn[Shape]])
{
	if *shape is Circle c
		printf("circle of radius %.1f\n", c.radius)
	else
		printf("%s with area %.1f\n", kind(shape), shape.area())
}

stretch: fun(shape: ptr[dyn[Shape]])
{
	match *shape
	{
		Circle @c => c.radius *= 2.0
		Square @s => s.side += 1.0
		else => {}
	}
}

main: fun
{
	var circle = Circle(6.0)
	var square = Square(3.0)
	describe(@circle)
	describe(@square)
	describe(@Triangle(4.0, 2.0))
	stretch(@circle)
	stretch(@square)
	printf("%s %.1f %.1f\n", kind(@circle), circle.radius, square.side)
}
```

```output
circle of radius 6.0
square with area 9.0
other with area 4.0
big circle 12.0 4.0
```

A tested type can be a generic instantiation, as in `*shape is Box[Circle]`, or a type parameter, as in `*shape is T`. Testing works through required traits too: a `dyn[Named]` made from a `Circle` is still a `Circle`. Patterns are covered in full in [Pattern matching](pattern-matching.md).

A type that doesn't implement the trait can never match, and a trait object can't be tested for another trait object type:

```celvi error
~ mod example
~
Shape: trait
{
	area: fun(self) -> f64
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => self.radius
}

Point: rec
{
	x: f64
}

kind: fun(shape: imm[dyn[Shape]]) -> i32 => match *shape
{
	Circle => 1
}

test: fun(shape: imm[dyn[Shape]]) -> bool => *shape is Point

again: fun(shape: imm[dyn[Shape]]) -> bool => *shape is dyn[Shape]
~
~ main: fun
~ {
~ }
```

```errors
This match doesn't handle every value of 'dyn[Shape]'
'Point' doesn't implement 'Shape'
Cannot test for 'dyn[Shape]'
```

## Owning a trait object

A pointer to a trait object doesn't own the value. To own one, a record puts the value in memory of its own and destroys it when it's done. `drop *p` runs the destructor of the value a `ptr[dyn[Shape]]` points to, found through its table, and a `ptr[dyn[Shape]]` converts to a plain `ptr`, so it can be freed. `Boxed` below works for any trait: `K: trait` makes `K` a trait parameter, and `of[T: K]` takes any value whose type implements it:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
~ ext
~ {
~ 	malloc: fun(size: usize) -> ptr
~ 	free: fun(memory: ptr)
~ }
~
Boxed[K: trait]: own rec
{
	object: pvt ptr[dyn[K]]

	of[T: K]: fun(value: T) -> Boxed[K]
	{
		val memory = ptr[T](malloc(sizeOf(T)))
		own *memory = value
		ret Boxed[K](memory)
	}

	*: op(self) -> imm[dyn[K]] => self.object
	*: op(mut self) -> ptr[dyn[K]] => self.object

	drop: op
	{
		printf("freeing %zu bytes\n", sizeOf(*self.object))
		drop *self.object
		free(self.object)
	}
}

Shape: trait
{
	area: fun(self) -> f64
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => self.radius * self.radius * 3.0
}

Label: own rec
{
	id: i32

	drop: op
	{
		printf("label %d gone\n", self.id)
	}
}

Tagged: own rec impl Shape
{
	label: Label
	side: f64

	area: fun(self) -> f64 => self.side * self.side
}

main: fun
{
	val shapes = [Boxed[Shape].of(Circle(1.0)), Boxed[Shape].of(Tagged(Label(7), 2.0))]
	for @shape in shapes
		printf("%.1f\n", (*shape).area())
}
```

```output
3.0
4.0
freeing 16 bytes
label 7 gone
freeing 8 bytes
```

Each `Boxed[Shape]` has the same size whatever it holds, so values of different types fit in one array. `own *memory = value` moves the value into memory that holds nothing yet. The `*` operators let `.area()` on a `Boxed[Shape]` reach the object ([Operators](operators.md)), and the destructor destroys the object, the `Tagged` one's `Label` included, before freeing its memory.

## Trait parameters

A type parameter declared `K: trait` takes a trait instead of a type. Inside the declaration, `dyn[K]` is a trait object of that trait, and `T: K` bounds another type parameter by it. A trait parameter can't be combined with other constraints, and its argument must be a trait:

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Shape: trait
{
	area: fun(self) -> f64
}

Named: trait
{
	name: fun(self) -> cstr
}

Circle: rec impl Shape + Named
{
	radius: f64

	area: fun(self) -> f64 => self.radius * self.radius * 3.0
	name: fun(self) -> cstr => "circle"
}

Square: rec impl Shape + Named
{
	side: f64

	area: fun(self) -> f64 => self.side * self.side
	name: fun(self) -> cstr => "square"
}

Pair[K: trait]: rec
{
	first: imm[dyn[K]]
	second: imm[dyn[K]]
}

holds[K: trait, T: K]: fun(item: imm[dyn[K]]) -> bool => *item is T

main: fun
{
	val circle = Circle(1.0)
	val square = Square(2.0)
	val shapes = Pair[Shape](@circle, @square)
	val names = Pair[Named](@circle, @square)
	printf("%.1f %s\n", shapes.first.area() + shapes.second.area(), names.second.name())
	printf("%d %d\n", holds[Shape, Circle](@circle), holds[Named, Circle](@square))
}
```

```output
7.0 square
1 0
```

```celvi error
~ mod example
~
Shape: trait
{
	area: fun(self) -> f64
}

Circle: rec impl Shape
{
	radius: f64

	area: fun(self) -> f64 => self.radius
}

Cell[K: trait]: rec
{
	object: ptr[dyn[K]]
}

first[K: trait + copy]: fun -> i32 => 0

second[T: dyn[Shape]]: fun(x: T) -> i32 => 0

main: fun
{
	val c: Cell[Circle]
}
```

```errors
Cannot combine 'trait' with other constraints
Cannot combine 'trait' with other constraints
Cannot use 'dyn' types as constraints
'Circle' is not a trait
```

A bound is written with the trait itself, as `T: Shape`; `dyn[Shape]` is a type, not a constraint.

`dyn` also takes a function type. `imm[dyn[fun[i32 -> i32]]]` points to any function or closure with that signature, including closures that captured values; see [Function values and closures](closures.md).
