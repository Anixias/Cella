# Language reference

| Files and names | |
| --- | --- |
| [Source files](source-files.md) | Which files a project has, and how each one starts. |
| [Lines and separators](lines.md) | Where a new line ends a statement, and how members are separated. |
| [Names](names.md) | What a name can be made of. |
| [Comments](comments.md) | Text the compiler skips. |
| [Documentation comments](documentation-comments.md) | Describe declarations for editors and `celvi docs`. |
| [Keywords](keywords.md) | Every keyword and what it does. |

| Declarations | |
| --- | --- |
| [`mod`](mod.md) | Groups declarations into modules, and names them from other modules. |
| [`use`](use.md) | Imports names from other modules. |
| [Visibility](visibility.md) | Decides where declarations and members can be used. |
| [`const`](const.md) | Declares values worked out while compiling. |
| [`val` and `var`](val.md) | Declare variables that cannot change, and ones that can. |
| [`fun`](fun.md) | Declares functions, methods, and `main`. |
| [`op`](op.md) | Declares operators, indexers, and loop operators for a type. |
| [`prop`, `get` and `set`](prop.md) | Declare members that are used like fields but run code. |
| [`rec`](rec.md) | Declares a record, a type made of named fields. |
| [`enum`](enum.md) | Declares a type whose values come from a list of cases. |
| [`union`](union.md) | Declares a type whose members share the same memory. |
| [`trait`](trait.md) | Declares a set of members that types can implement. |
| [`impl`](impl.md) | Implements traits for a type, and adds members to types. |
| [`ext`](ext.md) | Declares C functions and globals, and makes Celvi code usable from C. |
| [`new`](new.md) | Declares constructors and explicit conversions. |
| [`drop`](drop.md) | Declares destructors, and destroys a value through a pointer. |
| [`as`](as.md) | Declares implicit conversions. |

| Type parameters | |
| --- | --- |
| [Type parameters](type-parameters.md) | Make declarations work for any type, with arguments written, inferred, or defaulted. |
| [Value parameters](value-parameters.md) | Take compile-time integers in a declaration's brackets. |
| [Constraints](constraints.md) | Limit which types a type parameter accepts, and what generic code can do with them. |

| Types | |
| --- | --- |
| [Integers](integers.md) | Whole numbers of every width, signed and unsigned, and how they overflow. |
| [Floats](floats.md) | `f32` and `f64`, IEEE 754 floating-point numbers. |
| [`bool`](bool.md) | Holds `true` or `false`, the type of conditions. |
| [`char`](char.md) | Holds one Unicode character as its code point. |
| [`str` and `cstr`](str.md) | Point to text: UTF-8 with a length, or zero-terminated for C. |
| [`array`](array.md) | Holds a fixed number of values of one type. |
| [`ptr` and `imm`](ptr.md) | Point to values that can be written, or only read. |
| [Function types](function-types.md) | Hold functions, and C function pointers. |
| [`dyn`](dyn.md) | Reaches a value of any type that implements a trait. |
| [`fstr`](fstr.md) | Holds a string template for a function to write out. |
| [`never`](never.md) | Marks functions that never return. |

| Statements | |
| --- | --- |
| [`if`](if.md) | Runs a statement when a condition is true. |
| [`while` and `do`](while.md) | Repeat a statement while a condition is true. |
| [`loop`](loop.md) | Repeats a statement until a jump leaves it. |
| [`for`](for.md) | Runs a statement for each number in a range or each element of a collection. |
| [`break` and `cont`](break.md) | Leave a loop, or go on with its next pass. |
| [`match`](match.md) | Picks the first arm whose pattern fits a value. |
| [`defer`](defer.md) | Puts a statement off until its block ends. |
| [`when`](when.md) | Keeps or leaves out code depending on build flags. |

| Expressions | |
| --- | --- |
| [Literals](literals.md) | Write numbers, characters, strings, arrays, and `null` directly. |
| [Operators and precedence](operators.md) | Lists every operator, how tightly it binds, and which ones types can declare. |
| [Calls](calls.md) | Run functions, methods, and function values, and pick among overloads. |
| [Assignment](assignment.md) | Stores values in places with `=` and compound assignments. |
| [`is` and patterns](is.md) | Tests a value against a pattern, and lists every kind of pattern. |
| [`?`](question.md) | Unwraps a value or returns early from the function. |
| [`@` and `*`](address.md) | Take addresses, and reach the place a pointer points to. |
| [`own`](own.md) | Moves a value out of a place, and marks receivers and types that take values over. |
| [Lambdas](lambdas.md) | Write a function inside an expression, capturing variables by value. |
| [Templates](templates.md) | Put values into strings with holes, for a function to write out or the compiler to join. |
| [Conversions](conversions.md) | Turn a value of one type into another, on its own or as `Type(value)`. |
| [`sizeOf`, `alignOf` and `nameOf`](sizeof.md) | Give a type's size and alignment, or a declaration's name. |
| [`undef`](undef.md) | Leaves a variable without a value until it is filled. |
| [`panic`](panic.md) | Stops the program, with or without a message. |
| [`atomic`](atomic.md) | Accesses memory as one indivisible step, or orders accesses with a fence. |
| [`ret`](ret.md) | Returns from a function, with or without a value. |

| Projects | |
| --- | --- |
| [Project settings](project-settings.md) | Every setting a project file can hold. |
