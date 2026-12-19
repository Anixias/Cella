using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class TemplateNode(Token keyword, ImmutableArray<IDeclarationNode> members) : IDeclarationNode
{
	public Token Keyword { get; } = keyword;
	public ImmutableArray<IDeclarationNode> Members { get; } = members;
	public ImmutableArray<EnumCaseNode> Cases { get; init; } = [];
	public ImmutableArray<ITypeNode> Traits { get; init; } = [];
	public bool IsRequirement { get; init; }
	public ImmutableArray<int> NameIndexes { get; init; } = [];
	public Token? Binding { get; init; }
	public IExpressionNode? Source { get; init; }
	public IExpressionNode? Condition { get; init; }
	public required ImmutableArray<Token> SourceTokens { get; init; }
	public required int Start { get; init; }
	public required string FileName { get; init; }
	public required string FullPath { get; init; }
	public required IReadOnlyDictionary<string, bool> Flags { get; init; }
	public SourceLocation SourceLocation => Keyword.SourceLocation;
	
	public bool IsLoop => Keyword.Type == TokenType.KeywordFor;
}