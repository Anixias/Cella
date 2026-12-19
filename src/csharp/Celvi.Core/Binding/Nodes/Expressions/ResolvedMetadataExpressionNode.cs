using System.Collections.Immutable;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public enum MetadataKind
{
	TypeName,
	ListLength,
	ItemName,
	ItemIndex,
	HasItem,
	CaseValue,
	CaseTest,
	CaseHasDefault,
	FieldIsWritable,
	AttributeTest,
	AttributeAddress,
	TraitTest,
	ConstraintTest,
	FunctionValue,
	BoundMethod,
	MethodIsMut,
	ConstantValue,
	BoundSetter,
	ArgumentIsValue,
	ArgumentValue,
	FunctionIsGeneric,
	VariableAddress,
	SameType
}

public sealed class ResolvedMetadataExpressionNode(MetadataKind kind, TypeSymbol type, IExpressionNode syntax)
	: IResolvedExpressionNode
{
	public MetadataKind Kind { get; } = kind;
	public TypeSymbol Type { get; } = type;
	public IExpressionNode Syntax { get; } = syntax;
	public TypeSymbol? Described { get; init; }
	public MetadataLoop? Loop { get; init; }
	public TypeSymbol? Tested { get; init; }
	public MetadataListKind ListKind { get; init; }
	public FieldView? View { get; init; }
	public IResolvedExpressionNode? Subject { get; init; }
	public ImmutableArray<TypeParameterSymbol> DeclaredTypes { get; init; } = [];
	
	public ResolvedMetadataExpressionNode WithType(TypeSymbol type) => new(Kind, type, Syntax)
	{
		Described = Described,
		Loop = Loop,
		Tested = Tested,
		ListKind = ListKind,
		View = View,
		Subject = Subject,
		DeclaredTypes = DeclaredTypes
	};
}

public sealed class ResolvedTypeOfExpressionNode(TypeSymbol described, TypeSymbol type, IExpressionNode syntax)
	: IResolvedExpressionNode
{
	public TypeSymbol Described { get; } = described;
	public TypeSymbol Type { get; } = type;
	public IExpressionNode Syntax { get; } = syntax;
}