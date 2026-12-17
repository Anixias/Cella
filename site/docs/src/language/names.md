# Names

A name starts with a letter or `_` and goes on with letters, digits and `_`.

## Forms

```forms
count
Count
_offset
player2
größe
```

## Rules

- Letters are those of every script, letter-like numbers such as `Ⅻ` included. After the first character, a name can also have digits of every script, combining marks and connecting punctuation such as `_`.
- Names are case-sensitive: `count`, `Count` and `COUNT` are three names.
- Names are compared after Unicode normalization (NFC), so a name with `é` written as one character is the same as one with `e` followed by a combining accent.
- `_` on its own isn't a name. It stands for a value or parameter that is never used, and reading it is an error: "Cannot use '_' as a value". `_count` and `__` are names.
- A reserved [keyword](keywords.md) can't be a name: "'use' is a keyword". Contextual keywords can.
- The built-in type names, such as `i32`, `str` and `ptr`, and `Self` can't be declared: "Cannot use 'str' as a name".
- Any name is accepted, but the `Naming` lint gives a hint for names that don't follow their kind's style: PascalCase for types, traits and type parameters, and camelCase for the rest. `[Naming]` in the project file changes the styles.

## Example

```celvi
~ mod example
~
~ ext
~ {
~ 	printf: fun(format: cstr, ...) -> i32
~ }
~
Count: rec
{
	value: i32
}

roll: fun -> i32 => 4

main: fun
{
	val count = Count(1)
	val größe = 2
	val _ = roll()
	val player2 = count.value + größe
	printf("%d\n", player2)
}
```

```output
3
```

## See also

- [Names](../lexical-structure.md#names) in the guide
- [Naming](project-settings.md#naming) in project settings
- [Keywords](keywords.md)
