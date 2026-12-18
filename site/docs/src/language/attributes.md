# Attributes

An attribute attaches a constant value to a field, a type or an enum case, for code that reads it with [`typeOf`](typeof.md).

```celvi
~ mod example
~
~ use std.io.printLine
~
Label: rec
{
	text: str
}

Player: rec
{
	#Label("Hit points")
	health: i32
	speed: f32
}

main: fun
{
	for field in typeOf(Player).fields
	{
		if field is Label label
			printLine("{field.name}: {label.text}")
	}
}
```

```output
health: Hit points
```

## Syntax

```forms
#Type(arguments)
#Type
#Type.case
```

## Rules

- An attribute goes on its own line before a field, a record, an enum, an enum case, a function, property or constant of a record or enum, or a function, constant or variable of a module, after `#`. On a parameter it goes before the parameter's name, on the same line or the line before. A declaration can have several.
- Its value is any record or enum value that can be a constant, as for a [`const`](const.md). It's worked out once, where it's written.
- A record without arguments is written without parentheses: `#Hidden`. `#Hidden()` gets the hint "Redundant '()'".
- `own` records and enums, unions and built-in types can't be attributes.
- A declaration has at most one attribute of each type.
- Only fields, records, enums, enum cases, the functions, parameters, properties and constants of records and enums, and the functions, parameters, constants and variables of modules take attributes.
- The compiler gives attributes no meaning of their own, except that a declaration with an attribute is listed by every loop over its kind, in any module or project, as if it were public, a library exports it, and a function, constant or variable with an attribute is never reported as unused. Code reads them with `field is Type binding` in a loop over fields, `case is Type binding` in a loop over cases, `method is Type binding` in a loop over functions, methods, properties, constants, variables or parameters, and `typeOf(T) is Type binding` for a type.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'Range' is given more than once | A declaration has two attributes of the same type. Each one is reported. |
| Attributes must be constants | An attribute's value isn't a constant. |
| Attributes cannot depend on themselves | An attribute's value reads the attributes it belongs to. |
| Cannot use 'own' types as attributes | An attribute's type is `own`. |
| Cannot use unions as attributes | An attribute's type is a union. |
| Cannot use 'integer literal' as an attribute | An attribute isn't a record or enum value. |
| Cannot give attributes to variables | An attribute is on a variable of a record or enum. |
| Cannot give attributes to operators | An attribute is on an operator. |
| Cannot give attributes to members of traits and 'impl' blocks | An attribute is on a member of a trait or an `impl` block. |
| Cannot give attributes to these parameters | An attribute is on a parameter of a function in a trait or an `impl` block. |
| Cannot give attributes to members of enums | An attribute is on a property or another member of an enum that isn't a function. |

## See also

- [Type metadata](../type-metadata.md#attributes) in the guide
- [`typeOf`](typeof.md), [`rec`](rec.md), [`const`](const.md)
