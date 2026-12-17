using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class AttributeNode(Token hash, IExpressionNode value) : ISyntaxNode
{
	public Token Hash { get; } = hash;
	public IExpressionNode Value { get; } = value;
	public SourceLocation SourceLocation { get; } = hash.SourceLocation;
}