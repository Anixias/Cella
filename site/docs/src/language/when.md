# `when`

`when` keeps or leaves out code depending on the build's flags.

## Forms

```forms
when condition
{
	code
}
else when condition
{
	code
}
else
{
	code
}

use when condition

name: fun(parameters) when condition
```

## Rules

- A condition is made of flag names, `!`, `&&`, `||` and parentheses, with the usual precedence. Values, comparisons and calls aren't allowed, and a name that isn't a flag is an error: "Flag 'debg' not found".
- The first branch whose condition holds is kept, or `else` when none does. Its contents are compiled as if the `when` weren't there. The braces are required, and they don't start a scope, so a declaration inside stays visible after the block.
- Branches that aren't kept are parsed but not checked, so they can use names that exist only on other systems. Syntax errors are still reported.
- `when` blocks can surround declarations, members of types, enum cases, the members of an `ext` block, the contents of visibility blocks, statements and match arms.
- `use when condition`, right after the `mod` line, keeps or leaves out the whole file. A file has at most one.
- A `when` function is checked in every build. Where its condition doesn't hold, it doesn't exist, and every call to it is removed along with its arguments.
- The built-in flags include `windows`, `linux`, `x64`, `debug` and `release`. A project declares its own flags in `[Flags]`.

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
	when release
	{
		val mode: cstr = "release"
	}
	else when debug
	{
		val mode: cstr = "debug"
	}
	else
	{
		val mode: cstr = "other"
	}

	printf("%s\n", mode)
}
```

```output
debug
```

## See also

- [Conditional compilation](../conditional-compilation.md) in the guide, with the list of [built-in flags](../conditional-compilation.md#built-in-flags)
- [Project settings](project-settings.md#flags)
- [`match`](match.md)
