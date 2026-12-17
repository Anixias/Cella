using Celvi.Core.Binding.Constants;
using Celvi.Core.Text;

namespace Celvi.Core.Symbols;

public sealed class TypeInfoType(TypeSymbol described) : TypeSymbol($"typeOf({described.Name})")
{
	public TypeSymbol Described { get; } = described;
}

public sealed class FieldListType(TypeSymbol described) : TypeSymbol($"typeOf({described.Name}).fields")
{
	public TypeSymbol Described { get; } = described;
}

public sealed class FieldInfoType
	(FieldLoop loop) : TypeSymbol($"typeOf({loop.Described.Name}).fields[{loop.IndexName}]")
{
	public FieldLoop Loop { get; } = loop;
}

public sealed class FieldLoop(TypeSymbol described, string variableName, string indexName)
{
	public TypeSymbol Described { get; } = described;
	public string IndexName { get; } = indexName;
	
	public TypeParameterSymbol FieldType { get; } =
		new($"typeOf({described.Name}).fields[{indexName}].type", []) { IsImplicit = true };
	
	public LoopFieldSymbol Member => field ??= new(this, variableName);
	public List<TypeParameterSymbol> Narrowed { get; } = [];
	public FunctionSymbol? Owner { get; init; }
}

public sealed class LoopFieldSymbol(FieldLoop loop, string name) : FieldSymbol(name, null, true)
{
	public FieldLoop Loop { get; } = loop;
}

public sealed record FieldAttribute(TypeSymbol Type, Constant Value, SourceLocation Location);