using Celvi.Core.Binding;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Text;

namespace Celvi.Core.Symbols;

public enum MetadataListKind
{
	Fields,
	Cases,
	TypeArguments
}

public sealed class TypeInfoType(TypeSymbol described, string name) : TypeSymbol(name)
{
	public TypeSymbol Described { get; } = described;
}

public sealed class MetadataListType(TypeSymbol described, MetadataListKind kind, string name) : TypeSymbol(name)
{
	public TypeSymbol Described { get; } = described;
	public MetadataListKind Kind { get; } = kind;
}

public sealed class LoopItemType(MetadataLoop loop) : TypeSymbol(loop.ItemName)
{
	public MetadataLoop Loop { get; } = loop;
}

public sealed class MetadataLoop(MetadataListType list, string variableName, string indexName)
{
	public TypeSymbol Described { get; } = list.Described;
	public MetadataListKind Kind { get; } = list.Kind;
	public string ItemName { get; } = $"{list.Name}[{indexName}]";
	
	public TypeParameterSymbol ItemType => field ??= new(Kind == MetadataListKind.TypeArguments
		? ItemName
		: $"{ItemName}.type", []) { IsImplicit = true };
	
	public LoopFieldSymbol Member => field ??= new(this, variableName, false);
	public LoopFieldSymbol WritableMember => field ??= new(this, variableName, true);
	public List<TypeParameterSymbol> Narrowed { get; } = [];
	public FunctionSymbol? Owner { get; init; }
	public required FieldView View { get; init; }
}

public sealed record FieldView(ModuleIndex? Modules, FileSymbol File, TypeSymbol? Within, bool SeesAll)
{
	public bool CanRead(TypeSymbol owner, FieldSymbol field) =>
		SeesAll || Modules?.IsAccessible(owner, field.Visibility, File, Within) != false;
	
	public bool CanWrite(TypeSymbol owner, FieldSymbol field) =>
		SeesAll || Modules?.IsAccessible(owner, field.WriteVisibility, File, Within) != false;
}

public sealed class LoopFieldSymbol(MetadataLoop loop, string name, bool isWritable) : FieldSymbol(name, null, true)
{
	public MetadataLoop Loop { get; } = loop;
	public bool IsWritable { get; } = isWritable;
}

public sealed record AttributeValue(TypeSymbol Type, Constant Value, SourceLocation Location);