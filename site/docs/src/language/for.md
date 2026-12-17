# `for`

`for` runs a statement once for each number in a range, or for each element of an array or another collection.

## Forms

```forms
for name in start..end
	body

for name in start..=end
	body

for name in values
	body

for @name in values
	body

for name, count in source
	body
```

## Rules

- `start..end` counts up by one from `start` to just below `end`, and `start..=end` includes `end`. A range whose start is past its end gives no passes.
- Range bounds are integers or `char` values, never floats. They are evaluated once, before the first pass, and the loop variable has the type `start + end` would have.
- Over an array, `name` is each element by value: a copy, or the element moved out when it can't be copied, which uses up the array. `@name` is a pointer to each element instead: a `ptr[T]` when the array can be changed, and an `imm[T]` when it can't.
- A type defines its own `for` loops with an `in` operator, and the same forms then work on its values.
- `for x, i in source` also counts the passes from 0, including the ones `cont` cuts short. The count's type comes from how it's used, and is `i32` when nothing settles it.
- The loop variable and the count are new on each pass, read-only, and exist only in the body. A loop variable named `_` is one the body doesn't use; the count can't be `_`.
- `break` leaves the loop, and `cont` goes on with the next value. A label before `for` names the loop.

## Example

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
	var total = 0
	for i in 1..=4
		total += i

	var scores = [90, 75, 60]
	for @score in scores
		*score += 5

	for score, i in scores
		printf("%d: %d\n", i, score)

	printf("total %d\n", total)
}
```

```output
0: 95
1: 80
2: 65
total 10
```

## See also

- [`for` over ranges](../control-flow.md#for-over-ranges) and [Counting passes](../control-flow.md#counting-passes) in the guide
- [Looping over arrays](../arrays.md#looping-over-arrays)
- [`break` and `cont`](break.md)
