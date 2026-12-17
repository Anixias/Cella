# Conversions

A conversion turns a value of one type into a value of another, on its own where nothing can be lost, and written as `Type(value)` otherwise.

## Forms

```forms
Type(value)
```

## Rules

- A conversion happens on its own wherever a value is used as another type: a declaration with a type, an assignment, an argument, a returned value or an operand. Among the built-in types, only conversions that never lose anything happen this way:
  - a number to a numeric type that holds every value of its type exactly, such as `i32` to `i64`, `u8` to `i16`, `u32` to `usize` or `i32` to `f64`;
  - `ptr[T]` to `imm[T]`, `ptr` and `imm`, `imm[T]` and `ptr` to `imm`, and a pointer to an array to a pointer to its first element;
  - `cstr` to `imm`, `imm[u8]` and `imm[i8]`;
  - a pointer to a value to a trait object of a trait its type implements, such as `imm[Square]` to `dyn[Shape]`, a `dyn[mut K]` to a `dyn[K]`, and a trait object to one of a trait it requires, or to an untyped pointer as above (see [`dyn`](dyn.md));
  - `null` to any pointer, an `ext fun` to the matching `fun`, and a `str` to a [template](templates.md).
- Whether a value converts on its own depends on its type only, never on the value it holds. A constant of type `i32` doesn't become a `usize`, even when it would fit.
- Literals are the exception: a literal has no type until it's used, and takes the expected one when its value fits. "'300' doesn't fit in 'u8'", "Cannot convert type 'float literal' to 'i32'". A character literal is a `char`, not a number.
- Everything else among the built-in types is written `Type(value)`:
  - any number to any other numeric type; a float becomes an integer by dropping its fraction;
  - `bool` to an integer, as 0 or 1; nothing converts to `bool`;
  - `char` to and from integers, and enums without payloads to and from integers;
  - pointers to other pointer types, `imm[T]` to `ptr[T]` included, `cstr` to `ptr`, `ptr[u8]` and `ptr[i8]`, and `ptr` to `cstr`.
- A written conversion that can lose information is checked. A constant that doesn't fit is an error, "'300' doesn't fit in 'u8'", and other values are checked when the program runs, with overflow checks on: `conversion overflow`.
- Types declare their own conversions: [`as`](as.md) for ones that happen on their own, and [`new`](new.md) for ones that must be written. For `Type(value)`, a constructor of `Type` that takes the value comes before an `as`.
- A value converts at most once. Conversions never chain, so a value whose type needs two steps to reach the expected one doesn't convert, on its own or written: "Cannot convert type 'i32' to 'Arg'".
- An overload that takes the argument's own type wins over one that needs a conversion, and a type parameter is inferred from the argument's own type.
- A missing conversion where one would happen on its own: "Cannot convert type 'Id' to 'i64'". A written one with no conversion: "No constructor for 'i64' accepts argument of type 'Id'". Two conversions between the same types, declared on both sides: "Conversion from 'Source' to 'Name' is ambiguous".

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Celsius: rec
{
	degrees: f64

	as: op(value: f64) -> Celsius => Celsius(value)
}

show: fun(temperature: Celsius) => printf("%.1f C\n", temperature.degrees)

main: fun
{
	val small: u8 = 200
	val count: i32 = 17
	val wide: i64 = count
	val ratio: f64 = small
	printf("%lld %.1f %d %d\n", wide, ratio, i32(2.9), i32(true))
	printf("%c %u\n", char(count + 80), u32('a'))
	show(21.5)
	show(f64(count))
}
```

```output
17 200.0 2 1
a 97
21.5 C
17.0 C
```

```celvi error
~ mod example
~
Id: rec
{
	value: i32

	as: op(self) -> i32 => self.value
}

main: fun
{
	val limit: i32 = 3
	val size: usize = limit
	val wide: i64 = Id(4)
	val flag = bool(1)
}
```

```errors
Cannot convert type 'i32' to 'usize'
Cannot convert type 'Id' to 'i64'
No constructor for 'bool' accepts argument of type 'integer literal'
```

## See also

- [Conversions](../conversions.md) in the guide
- [Implicit numeric conversions](../numbers.md#implicit-numeric-conversions) in the guide
- [`as`](as.md), [`new`](new.md), [Integers](integers.md), [Floats](floats.md), [`ptr` and `imm`](ptr.md)
