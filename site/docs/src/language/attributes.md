# Attributes

An attribute attaches a constant value to a field, for code that loops over the field with [`typeOf`](typeof.md) to read.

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

- An attribute goes on its own line before a field, after `#`. A field can have several, one per line.
- Its value is any record or enum value that can be a constant, as for a [`const`](const.md). It's worked out once, where it's written.
- A record without arguments is written without parentheses: `#Hidden`. `#Hidden()` gets the hint "Redundant '()'".
- `own` records and enums, unions and built-in types can't be attributes.
- A field has at most one attribute of each type.
- Only fields take attributes.
- The compiler gives attributes no meaning of their own. Code reads them with `field is Type binding` in a loop over fields.

## Diagnostics

| Message | Cause |
| --- | --- |
| 'Range' is given more than once | A field has two attributes of the same type. Each one is reported. |
| Attributes must be constants | An attribute's value isn't a constant. |
| Cannot use 'own' types as attributes | An attribute's type is `own`. |
| Cannot use unions as attributes | An attribute's type is a union. |
| Cannot use 'integer literal' as an attribute | An attribute isn't a record or enum value. |
| Cannot give attributes to functions | An attribute is on something other than a field. |

## See also

- [Type metadata](../type-metadata.md#attributes) in the guide
- [`typeOf`](typeof.md), [`rec`](rec.md), [`const`](const.md)
