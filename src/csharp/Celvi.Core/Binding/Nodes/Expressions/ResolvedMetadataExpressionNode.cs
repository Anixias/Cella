using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public enum MetadataKind
{
	TypeName,
	FieldCount,
	FieldName,
	FieldIndex,
	HasField,
	AttributeTest,
	AttributeAddress,
	TraitTest
}

public sealed class ResolvedMetadataExpressionNode(MetadataKind kind, TypeSymbol type, IExpressionNode syntax)
	: IResolvedExpressionNode
{
	public MetadataKind Kind { get; } = kind;
	public TypeSymbol Type { get; } = type;
	public IExpressionNode Syntax { get; } = syntax;
	public TypeSymbol? Described { get; init; }
	public FieldLoop? Loop { get; init; }
	public TypeSymbol? Tested { get; init; }
	
	public ResolvedMetadataExpressionNode WithType(TypeSymbol type) => new(Kind, type, Syntax)
	{
		Described = Described,
		Loop = Loop,
		Tested = Tested
	};
}

public sealed class ResolvedTypeOfExpressionNode(TypeSymbol described, TypeSymbol type, IExpressionNode syntax)
	: IResolvedExpressionNode
{
	public TypeSymbol Described { get; } = described;
	public TypeSymbol Type { get; } = type;
	public IExpressionNode Syntax { get; } = syntax;
}