using System.Collections.Immutable;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public interface IResolvedExpressionNode : IResolvedNode
{
	TypeSymbol Type { get; }
	IExpressionNode Syntax { get; }
}

[TreeVisitor<IResolvedExpressionNode>]
public partial interface IResolvedExpressionNodeVisitor;

[TreeVisitor<IResolvedExpressionNode>]
public partial interface IResolvedExpressionNodeVisitor<out T>;

public sealed class ResolvedInvalidExpressionNode(IExpressionNode syntax, TypeSymbol? type = null)
	: IResolvedExpressionNode
{
	public TypeSymbol Type { get; } = type ?? NativeSymbols.Invalid;
	public IExpressionNode Syntax { get; } = syntax;
	public ImmutableArray<IResolvedExpressionNode> Parts { get; init; } = [];
	public ImmutableArray<LocalVariableSymbol> Bindings { get; init; } = [];
	public bool NeedsTargetType { get; init; }
	
	public ResolvedInvalidExpressionNode With(ImmutableArray<IResolvedExpressionNode>? parts = null,
		ImmutableArray<LocalVariableSymbol>? bindings = null) => new(Syntax, Type)
	{
		Parts = parts ?? Parts,
		Bindings = bindings ?? Bindings,
		NeedsTargetType = NeedsTargetType
	};
}