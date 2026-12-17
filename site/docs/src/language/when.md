# `when`

`when` keeps or leaves out code depending on the build's flags.

```celvi
~ mod example
~
~ use std.io.printLine
~
main: fun
{
	when release
	{
		val mode = "release"
	}
	else when debug
	{
		val mode = "debug"
	}
	else
	{
		val mode = "other"
	}

	printLine(mode)
}
```

```output
debug
```

## Syntax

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

## Conditions

A condition is made of flag names, `!`, `&&`, `||`, and parentheses, with the usual precedence. Values, comparisons, and calls are not allowed, and a name that is not a flag is an error.

The built-in flags include `windows`, `linux`, `x64`, `debug`, and `release`. A project declares its own flags in `[Flags]`.

## Branches

The first branch whose condition holds is kept, or `else` when none does. Its contents are compiled as if the `when` were not there.

The braces are required. They do not start a scope, so a declaration inside stays visible after the block.

Branches that are not kept are parsed but not checked, so they can use names that exist only on other systems. Syntax errors in them are still reported.

## Where it goes

`when` blocks can surround declarations, members of types, enum cases, the members of an `ext` block, the contents of visibility blocks, statements, and match arms.

```celvi
~ mod example
~
~ use std.io.printLine
~
when debug
{
	buildName: fun -> str => "a debug build"
}
else
{
	buildName: fun -> str => "a release build"
}

main: fun
{
	printLine(buildName())
}
```

```output
a debug build
```

`use when condition`, right after the `mod` line, keeps or leaves out the whole file. A file has at most one.

## `when` functions

A `when` function is checked in every build. Where its condition does not hold, it does not exist, and every call to it is removed along with its arguments.

```celvi
~ mod example
~
~ use std.io.printLine
~
log: fun(text: str) when debug
{
	printLine(text)
}

main: fun
{
	log("checking")
	printLine("done")
}
```

```options
--release
```

```output
done
```

In a release build, `debug` does not hold, so the call to `log` is removed and the program prints only `done`.

## Diagnostics

| Message | Cause |
| --- | --- |
| Flag 'debg' not found | A condition names something that is not a flag. |

## See also

- [Conditional compilation](../conditional-compilation.md) in the guide, with the list of [built-in flags](../conditional-compilation.md#built-in-flags)
- [Project settings](project-settings.md#flags)
- [`match`](match.md)
