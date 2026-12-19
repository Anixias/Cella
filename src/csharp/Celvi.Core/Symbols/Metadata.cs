using System.Collections.Immutable;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Symbols;

public enum MetadataListKind
{
	Fields,
	Cases,
	TypeArguments,
	Payload,
	Functions,
	Methods,
	Constants,
	Properties,
	Parameters,
	TypeParameters,
	Variables,
	Types,
	Modules
}

public sealed class TypeInfoType(TypeSymbol described, string name) : TypeSymbol(name)
{
	public TypeSymbol Described { get; } = described;
}

public sealed class ModuleType(ModulePathSymbol path, ModuleIndex index)
	: TypeSymbol(path.Path.Length == 0 ? "mod" : path.Path)
{
	public ModulePathSymbol Path { get; } = path;
	public ModuleIndex Index { get; } = index;
	
	public static bool Describes(TypeSymbol type) => type is ModuleType or TypeParameterSymbol { IsModule: true };
	
	public static string DescribeForm(TypeSymbol described) => Describes(described) ? "modOf" : "typeOf";
}

public sealed class ModuleInfoType(TypeSymbol described, string name) : TypeSymbol(name)
{
	public TypeSymbol Described { get; } = described;
}

public sealed class MetadataListType(TypeSymbol described, MetadataListKind kind, string name) : TypeSymbol(name)
{
	public TypeSymbol Described { get; } = described;
	public MetadataListKind Kind { get; } = kind;
	public MetadataLoop? CaseLoop { get; init; }
	public MetadataLoop? FunctionLoop { get; init; }
}

public sealed class LoopItemType(MetadataLoop loop) : TypeSymbol(loop.ItemName)
{
	public MetadataLoop Loop { get; } = loop;
}

public sealed class FixedItemType(MetadataLoop loop, MetadataItem item) : TypeSymbol(loop.ItemName)
{
	public MetadataLoop Loop { get; } = loop;
	public MetadataItem Item { get; } = item;
}

public sealed class MetadataLoop(MetadataListType list, string variableName)
{
	public TypeSymbol Described { get; } = list.Described;
	public MetadataListKind Kind { get; } = list.Kind;
	public MetadataLoop? CaseLoop { get; } = list.CaseLoop;
	public MetadataLoop? FunctionLoop { get; } = list.FunctionLoop;
	public MetadataListType? ParameterList { get; set; }
	public MetadataListType? TypeParameterList { get; set; }
	public List<MetadataInstantiation> Instantiations { get; } = [];
	public List<TypeDerivation> Derivations { get; } = [];
	
	public MetadataInstantiation? FindInstantiation(TypeSymbol standIn) =>
		Instantiations.FirstOrDefault(instantiation => instantiation.StandIn == standIn);
	
	public string VariableName { get; } = variableName;
	
	public string ItemName { get; } =
		$"{ModuleType.DescribeForm(list.Described)}[{list.Described.Name}].{DescribeItem(list.Kind)}";
	
	public MetadataListType? PayloadList { get; set; }
	
	public TypeParameterSymbol ItemType => field ??=
		new(Kind is MetadataListKind.TypeArguments or MetadataListKind.Types or MetadataListKind.Modules
			? VariableName
			: $"{VariableName}.type", []) { IsImplicit = true, IsModule = Kind == MetadataListKind.Modules };
	
	public TypeParameterSymbol ValueType => field ??= new($"{VariableName}.type", []) { IsImplicit = true };
	public LoopFieldSymbol Member => field ??= new(this, VariableName, false);
	public LoopFieldSymbol WritableMember => field ??= new(this, VariableName, true);
	public List<TypeParameterSymbol> Narrowed { get; } = [];
	public FunctionSymbol? Owner { get; init; }
	public required FieldView View { get; init; }
	
	private static string DescribeItem(MetadataListKind kind) => kind switch
	{
		MetadataListKind.Fields => "field",
		MetadataListKind.Cases => "case",
		MetadataListKind.TypeArguments => "typeArgument",
		MetadataListKind.Functions => "function",
		MetadataListKind.Methods => "method",
		MetadataListKind.Constants => "constant",
		MetadataListKind.Properties => "property",
		MetadataListKind.Parameters => "parameter",
		MetadataListKind.TypeParameters => "typeParameter",
		MetadataListKind.Variables => "variable",
		MetadataListKind.Types => "type",
		MetadataListKind.Modules => "module",
		_ => "case.field"
	};
}

public sealed record FieldView(ModuleIndex? Modules, FileSymbol File, TypeSymbol? Within, bool SeesAll)
{
	public bool CanRead(TypeSymbol owner, FieldSymbol field) => CanUse(owner, field.Visibility, field.Node);
	
	public bool CanUse(TypeSymbol owner, Visibility visibility, object? declaration) =>
		SeesAll || IsAttributed(declaration) || Modules?.IsAccessible(owner, visibility, File, Within) != false;
	
	public bool CanWrite(TypeSymbol owner, FieldSymbol field) => CanUse(owner, field.WriteVisibility, field.Node);
	
	public bool CanSee(Symbol symbol) => HasAttributes(symbol) || Modules?.IsVisible(symbol, File) != false;
	
	public static bool HasAttributes(Symbol symbol) => IsAttributed(GetDeclaration(symbol));
	
	public bool CanWrite(GlobalSymbol global) =>
		IsAttributed(global.Syntax) || Modules?.IsVisible(global, global.WriteVisibility, File) != false;
	
	private static object? GetDeclaration(Symbol symbol) => symbol switch
	{
		FunctionSymbol function => function.Syntax,
		GlobalSymbol global => global.Syntax,
		RecordSymbol record => record.Node,
		EnumSymbol enumType => enumType.Node,
		PropertySymbol property => property.Node,
		_ => null
	};
	
	private static bool IsAttributed(object? declaration) => declaration switch
	{
		FieldNode field => !field.Attributes.IsEmpty,
		FunctionNode function => !function.Attributes.IsEmpty,
		GlobalNode global => !global.Attributes.IsEmpty,
		PropertyNode property => !property.Attributes.IsEmpty,
		RecordNode record => !record.Attributes.IsEmpty,
		EnumNode enumType => !enumType.Attributes.IsEmpty,
		_ => false
	};
}

public sealed class LoopFieldSymbol(MetadataLoop loop, string name, bool isWritable) : FieldSymbol(name, null, true)
{
	public MetadataLoop Loop { get; } = loop;
	public bool IsWritable { get; } = isWritable;
}

public sealed class MetadataInstantiation(TypeParameterSymbol standIn, ImmutableArray<TypeSymbol> arguments)
{
	public TypeParameterSymbol StandIn { get; } = standIn;
	public ImmutableArray<TypeSymbol> Arguments { get; } = arguments;
	public List<TypeParameterSymbol> Narrowed { get; } = [];
}

public enum DerivationSource
{
	Attribute,
	Conformance
}

public sealed record TypeDerivation
(
	DerivationSource Source,
	TypeSymbol? Subject,
	TypeSymbol Pattern,
	ImmutableArray<TypeParameterSymbol> Variables
);

public sealed record MetadataItem(int Index, string Name, FieldSymbol? Field, EnumCaseSymbol? Case, TypeSymbol? Type)
{
	public FunctionInfo? Function { get; init; }
	public FunctionInfo? Setter { get; init; }
	public GlobalInfo? Global { get; init; }
	public object? Declaration { get; init; }
	public TypeSymbol? ValueType { get; init; }
}

public sealed record AttributeValue(TypeSymbol Type, Constant Value, SourceLocation Location);