# Integers

Integers are whole numbers, signed or unsigned, from 8 to 128 bits wide, plus two as wide as a pointer.

## Forms

```forms
i8    i16   i32   i64   i128   isize
u8    u16   u32   u64   u128   usize
```

Literals:

```forms
42   1_000   0xFF   0b1010   0o755
42u8   -128i8   4usize   5u
```

## Rules

- The `i` types are signed and use two's complement, and the `u` types are unsigned. The table below gives each type's size and range. An integer's alignment is its size.
- `isize` and `usize` are as wide as a pointer, 8 bytes on the 64-bit targets Celvi builds for. `usize` is the type of sizes, lengths and indexes, the type `sizeOf` and `alignOf` give, and `isize` the type of the difference between two pointers.
- The default is `0`: `i32()` gives it, and a `var` declared without a value starts with it. Integers can be copied.
- A literal without a suffix takes the type that's expected, if its value fits. With none expected, it's an `i32`, or an `i64` or `i128` when its value needs one. A suffix names the type, as in `300u16`, and a bare `u` makes a literal that takes any unsigned type, `u32` when nothing decides or a wider one when its value needs it, but never a signed one: "Cannot convert type 'unsigned integer literal' to 'i32'". A value that doesn't fit is an error: "'300' doesn't fit in 'u8'". [Literals](literals.md) has the full syntax.
- `+`, `-`, `*`, `/` and `%` do arithmetic. Prefix `-` works only on signed types: "Operator '-' cannot be applied to 'u32'". Division truncates toward zero, and a remainder has the sign of the left operand. `&`, `|`, `^` and `~` work on bits, `<<` and `>>` shift, and `<<<` and `>>>` rotate.
- Operands of two types meet in the type both convert to without loss, and a signed and an unsigned one in the smallest signed type that holds both, so `u8 + i8` is an `i16`. Where there's none, it's an error: "No operation defined for '*' between 'usize' and 'i64'". Any two integer types can be compared, by value, so -1 is less than every unsigned number.
- When overflow checks are on, a result of `+`, `-`, `*` or prefix `-`, or of their compound assignments, that doesn't fit its type stops the program: "addition overflow", "subtraction overflow", "multiplication overflow" or "negation overflow". When they're off, the result wraps around. They're on in debug builds and off in release builds, unless the `OverflowChecks` setting says otherwise.
- With constant operands, overflow is a compile error in every build: "Addition overflows 'u8'".
- `+%`, `-%` and `*%`, and `+%=`, `-%=` and `*%=`, wrap around in every build. They work only on integers. There's no wrapping negation; `0 -% x` gives one.
- Dividing by zero stops the program with "division by zero", and dividing the smallest signed value by -1 stops it with "division overflow", in every build. A constant zero divisor is an error: "Division by zero".
- A shift's result has the left operand's type, and `>>` copies the sign bit into a signed value. A constant amount must be less than the width: "Shift amount 32 is out of range for 'u32'". An amount known only at run time that's the width or more, or negative, shifts every bit out, giving 0, or -1 for a right shift of a negative value. A rotation's amount wraps around the width.
- An integer converts on its own only to a type that holds all its values. Among the fixed-width types, a signed one converts to any wider signed one, and an unsigned one to any wider one of either sign. `i8`, `i16`, `i32`, `u8` and `u16` convert to `isize`, and `u8`, `u16` and `u32` to `usize`; `isize` converts to `i64` and `i128`, and `usize` to `u64`, `u128` and `i128`. `i8`, `i16`, `u8` and `u16` convert to `f32`, and those, `i32` and `u32` to `f64`. Anything else is written out, as in `usize(count)`: "Cannot convert type 'i32' to 'usize'".
- `T(x)` converts between any two numeric types, and to an integer from a `bool` or a `char`. A constant that doesn't fit is an error, "'300' doesn't fit in 'u8'". At run time, with overflow checks on, a value that doesn't fit stops the program with "conversion overflow"; with them off, the low bits are kept, and a float is cut off at the type's limits, a NaN becoming 0.
- The standard library gives every integer type `minValue` and `maxValue` constants, as in `i32.maxValue`.

## Ranges

| Type | Size | Smallest | Largest |
| --- | --- | --- | --- |
| `i8` | 1 | -128 | 127 |
| `i16` | 2 | -32768 | 32767 |
| `i32` | 4 | -2147483648 | 2147483647 |
| `i64` | 8 | -2⁶³ | 2⁶³ - 1 |
| `i128` | 16 | -2¹²⁷ | 2¹²⁷ - 1 |
| `isize` | 8 | -2⁶³ | 2⁶³ - 1 |
| `u8` | 1 | 0 | 255 |
| `u16` | 2 | 0 | 65535 |
| `u32` | 4 | 0 | 4294967295 |
| `u64` | 8 | 0 | 2⁶⁴ - 1 |
| `u128` | 16 | 0 | 2¹²⁸ - 1 |
| `usize` | 8 | 0 | 2⁶⁴ - 1 |

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
hash: fun(text: str) -> u32
{
	var result: u32 = 2166136261
	for i in 0..text.byteLength
	{
		result ^= text[i]
		result *%= 16777619
	}

	ret result
}

increment: fun(value: u8) -> u8 => value + 1

main: fun
{
	val small: u8 = 200
	val negative: i8 = -100
	val sum = small + negative
	val wide: i32 = 300
	printf("%d %zu %d\n", sum, sizeOf(sum), u8(wide & 0xFF))
	printf("%d %d %d\n", -7 / 2, -7 % 2, i32.maxValue)
	printf("%u\n", hash("abc"))
	printf("%d\n", increment(255))
}
```

```output
100 2 44
-3 -1 2147483647
440920331
Panic at main.ce:20:36: addition overflow
```

## See also

- [Integer types](../numbers.md#integer-types) in the guide, with [Overflow](../numbers.md#overflow) and [Wrapping operators](../numbers.md#wrapping-operators)
- [Floats](floats.md), [`char`](char.md)
- [Literals](literals.md), [Operators and precedence](operators.md), [Conversions](conversions.md)
- [Project settings](project-settings.md)
