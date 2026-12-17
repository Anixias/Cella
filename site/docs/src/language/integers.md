# Integers

Integers are whole numbers, signed or unsigned, from 8 to 128 bits wide, plus two as wide as a pointer.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val count = 7
	val total: u64 = 3000000000
	printLine("{count / 2} {count % 2} {total * 2} {i32.maxValue}")
}
```

```output
3 1 6000000000 2147483647
```

## Syntax

```forms
i8    i16   i32   i64   i128   isize
u8    u16   u32   u64   u128   usize
```

```forms
42   1_000   0xFF   0b1010   0o755
42u8   -128i8   4usize   5u
```

## Representation

The `i` types are signed and use two's complement, and the `u` types are unsigned. An integer's alignment is its size.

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

`isize` and `usize` are as wide as a pointer, 8 bytes on the 64-bit targets Celvi builds for. `usize` is the type of sizes, lengths, and indexes, and the type `sizeOf` and `alignOf` give. `isize` is the type of the difference between two pointers.

The default is `0`. `i32()` gives it, and a `var` declared without a value starts with it. Integers copy.

The standard library gives every integer type `minValue` and `maxValue` constants, as in `i32.maxValue`.

## Literals

A literal without a suffix takes the type that is expected, if its value fits. With none expected, it is an `i32`, or an `i64` or `i128` when its value needs one.

A suffix names the type, as in `300u16`. A bare `u` makes a literal that takes any unsigned type, but never a signed one. It is a `u32` when nothing decides, or a wider type when its value needs it.

A value that does not fit its type is an error. [Literals](literals.md) has the full syntax.

## Arithmetic

`+`, `-`, `*`, `/`, and `%` do arithmetic. Prefix `-` works only on signed types. Division truncates toward zero, and a remainder has the sign of the left operand.

Dividing by zero stops the program in every build, and so does dividing the smallest signed value by -1. A constant zero divisor is an error.

Operands of two types meet in the type both convert to without loss. A signed and an unsigned operand meet in the smallest signed type that holds both, so `u8 + i8` is an `i16`. Where there is none, it is an error.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val small: u8 = 200
	val negative: i8 = -100
	val sum = small + negative
	printLine("{sum} {sizeOf(sum)} {-7 / 2} {-7 % 2}")
}
```

```output
100 2 -3 -1
```

Any two integer types can be compared, by value, so -1 is less than every unsigned number.

## Overflow

When overflow checks are on, a result of `+`, `-`, `*`, or prefix `-` that does not fit its type stops the program, and so does the result of one of their compound assignments. When the checks are off, the result wraps around. They are on in debug builds and off in release builds, unless the `OverflowChecks` setting says otherwise.

With constant operands, overflow is a compile error in every build.

`+%`, `-%`, and `*%`, and `+%=`, `-%=`, and `*%=`, wrap around in every build. They work only on integers. There is no wrapping negation, and `0 -% x` gives one.

```celvi
~ mod example
~
~ use std.io.printLine
~
increment: fun(value: u8) -> u8 => value + 1

main: fun
{
	val max: u8 = 255
	printLine("{max +% 1}")
	printLine("{increment(max)}")
}
```

```output
0
Panic at main.ce:5:36: addition overflow
```

## Bits and shifts

`&`, `|`, `^`, and `~` work on bits, `<<` and `>>` shift, and `<<<` and `>>>` rotate.

A shift's result has the left operand's type, and `>>` copies the sign bit into a signed value. A constant amount must be less than the width. An amount known only at run time that is the width or more, or negative, shifts every bit out. The result is 0, or -1 for a right shift of a negative value. A rotation's amount wraps around the width.

## Conversions

An integer converts on its own only to a type that holds all its values. Among the fixed-width types, a signed type converts to any wider signed type, and an unsigned type to any wider type of either sign. The table lists the rest.

| From | Also converts on its own to |
| --- | --- |
| `i8`, `i16` | `isize`, `f32`, `f64` |
| `i32` | `isize`, `f64` |
| `u8`, `u16` | `isize`, `usize`, `f32`, `f64` |
| `u32` | `usize`, `f64` |
| `isize` | `i64`, `i128` |
| `usize` | `u64`, `u128`, `i128` |

Anything else is written out, as in `usize(count)`. `T(x)` converts between any two numeric types, and to an integer from a `bool` or a `char`.

A constant that does not fit is an error. At run time with overflow checks on, a value that does not fit stops the program. With them off, the low bits are kept, and a float is cut off at the type's limits, with a NaN becoming 0.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	val wide: i32 = 300
	val count: i32 = 5
	val length = usize(count) + 1
	printLine("{u8(wide & 0xFF)} {length} {i32('A')} {u8(true)}")
}
```

```output
44 6 65 1
```

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot convert type 'unsigned integer literal' to 'i32' | A literal with the `u` suffix is used where a signed type is expected. |
| '300' doesn't fit in 'u8' | A literal or a converted constant does not fit its type. |
| Operator '-' cannot be applied to 'u32' | Prefix `-` is used on an unsigned type. |
| division by zero | A value is divided by zero. This panic stops the program. |
| division overflow | The smallest signed value is divided by -1. This panic stops the program. |
| Division by zero | A divisor is a constant zero. |
| No operation defined for '*' between 'usize' and 'i64' | Two integer types have no type to meet in. |
| addition overflow | A `+` or `+=` overflows with overflow checks on. This panic stops the program. |
| subtraction overflow | A `-` or `-=` overflows with overflow checks on. This panic stops the program. |
| multiplication overflow | A `*` or `*=` overflows with overflow checks on. This panic stops the program. |
| negation overflow | A prefix `-` overflows with overflow checks on. This panic stops the program. |
| Addition overflows 'u8' | Arithmetic on constant operands overflows. |
| Shift amount 32 is out of range for 'u32' | A constant shift amount is not less than the width. |
| Cannot convert type 'i32' to 'usize' | A conversion that does not happen on its own is not written out. |
| conversion overflow | A value converted at run time does not fit, with overflow checks on. This panic stops the program. |

## See also

- [Integer types](../numbers.md#integer-types) in the guide, with [Overflow](../numbers.md#overflow) and [Wrapping operators](../numbers.md#wrapping-operators)
- [Floats](floats.md), [`char`](char.md)
- [Literals](literals.md), [Operators and precedence](operators.md), [Conversions](conversions.md)
- [Project settings](project-settings.md)
