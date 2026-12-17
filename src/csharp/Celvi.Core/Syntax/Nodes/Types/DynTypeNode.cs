using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class DynTypeNode(Token keyword, Token? mutKeyword, ITypeNode trait, Token closeBracket) : ITypeNode
{
	public Token? MutKeyword { get; } = mutKeyword;
	public ITypeNode Trait { get; } = trait;
	
	public SourceLocation SourceLocation { get; } = keyword.SourceLocation with
	{
		Range = keyword.SourceLocation.Range.Join(closeBracket.SourceLocation.Range)
	};
}