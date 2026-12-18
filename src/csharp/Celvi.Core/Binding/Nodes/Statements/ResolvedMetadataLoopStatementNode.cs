using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedMetadataLoopStatementNode
(
	MetadataLoop loop,
	LocalVariableSymbol variable,
	IResolvedStatementNode body,
	LabelSymbol? label,
	IStatementNode syntax
) : IResolvedStatementNode
{
	public MetadataLoop Loop { get; } = loop;
	public LocalVariableSymbol Variable { get; } = variable;
	public LocalVariableSymbol? Index { get; init; }
	public IResolvedStatementNode Body { get; } = body;
	public LabelSymbol? Label { get; } = label;
	public IStatementNode Syntax { get; } = syntax;
}