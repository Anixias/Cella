namespace Cella.Bindings;

internal abstract record BindingType
{
	public abstract string Write();
}

internal sealed record NamedType(string Name) : BindingType
{
	public override string Write() => Name;
}

internal sealed record PointerType(BindingType? Target, bool IsReadOnly) : BindingType
{
	public override string Write()
	{
		var name = IsReadOnly ? "imm" : "ptr";
		return Target is null ? name : $"{name}[{Target.Write()}]";
	}
}

internal sealed record ArrayType(BindingType Element, long Length) : BindingType
{
	public override string Write() => $"array[{Element.Write()}, {Length}]";
}

internal sealed record CallbackType(IReadOnlyList<BindingType> Parameters, BindingType? Result) : BindingType
{
	public const string Wrapper = "Callback";
	
	public override string Write()
	{
		var parameters = string.Join(", ", Parameters.Select(static type => type.Write()));
		var result = Result is null ? "" : $"-> {Result.Write()}";
		var separator = parameters.Length > 0 && result.Length > 0 ? " " : "";
		return $"{Wrapper}[ext fun[{parameters}{separator}{result}]]";
	}
}

internal enum BitFieldKind
{
	Unsigned,
	Signed,
	Bool
}

internal sealed record BitField(int Offset, int Width, BitFieldKind Kind, bool IsEnum);
internal sealed record Field(string Name, BindingType Type, long Offset, long Size, BitField? Bits = null);
internal sealed record Storage(string Name, int UnitBits, long Count);
internal abstract record Declaration(string Source, string Name);

internal sealed record RecordDeclaration
(
	string Source,
	string Name,
	bool IsUnion,
	IReadOnlyList<Field> Fields,
	long Size,
	Storage? Storage
) : Declaration(Source, Name);

internal sealed record EnumDeclaration
(
	string Source,
	string Name,
	string Tag,
	IReadOnlyList<(string Name, long Value)> Cases
) : Declaration(Source, Name);

internal sealed record ConstantDeclaration(string Source, string Name, string Type, string Value)
	: Declaration(Source, Name);

internal sealed record GlobalDeclaration(string Source, string Name, BindingType Type, bool IsReadOnly)
	: Declaration(Source, Name);

internal sealed record FunctionDeclaration
(
	string Source,
	string Name,
	IReadOnlyList<(string Name, BindingType Type)> Parameters,
	BindingType? Result,
	bool IsVariadic,
	bool IsWrapper
) : Declaration(Source, Name);

internal sealed record Skipped(string Name, string Reason);

internal sealed record LibraryBindings
(
	BindingTarget Target,
	IReadOnlyList<Declaration> Declarations,
	IReadOnlyList<Skipped> Skipped,
	IReadOnlyList<string> FunctionMacros,
	IReadOnlyList<string> Wrappers
);