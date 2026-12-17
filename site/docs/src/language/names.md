# Names

A name starts with a letter or `_` and goes on with letters, digits, and `_`.

```celvi
~ mod example
~
~ use std.io.printLine
~
Count: rec
{
	value: i32
}

main: fun
{
	val count = Count(1)
	val größe = 2
	val player2 = count.value + größe
	printLine("{player2}")
}
```

```output
3
```

## Syntax

```forms
count
Count
_offset
player2
größe
```

## Characters

Letters are those of every script, letter-like numbers such as `Ⅻ` included. After the first character, a name can also have digits of every script, combining marks, and connecting punctuation such as `_`.

Names are case-sensitive, so `count`, `Count`, and `COUNT` are three names. Names are compared after Unicode normalization (NFC). A name with `é` written as one character is the same as one with `e` followed by a combining accent.

## Unused values

`_` on its own is not a name. It stands for a value or parameter that is never used, and reading it is an error. `_count` and `__` are names.

```celvi
~ mod example
~
~ use std.io.printLine
~
roll: fun -> i32 => 4

first: fun(value: i32, _: i32) -> i32 => value

main: fun
{
	val _ = roll()
	printLine("{first(5, 6)}")
}
```

```output
5
```

## Reserved names

A reserved [keyword](keywords.md) cannot be a name. Contextual keywords can.

The built-in type names, such as `i32`, `str`, and `ptr`, and `Self` cannot be declared.

## Naming style

Any name is accepted, but the `Naming` lint gives a hint for names that do not follow their kind's style. The styles are PascalCase for types, traits, and type parameters, and camelCase for the rest. `[Naming]` in the project file changes them.

## Diagnostics

| Message | Cause |
| --- | --- |
| Cannot use '_' as a value | `_` is read. |
| 'use' is a keyword | A reserved keyword is used as a name. |
| Cannot use 'str' as a name | A built-in type name or `Self` is declared. |

## See also

- [Names](../lexical-structure.md#names) in the guide
- [Naming](project-settings.md#naming) in project settings
- [Keywords](keywords.md)
