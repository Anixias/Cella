using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class RecordNode
(
	Token identifier,
	IEnumerable<Token> modifiers,
	IEnumerable<IDeclarationNode> members
) : IDeclarationNode
{
	public SourceLocation SourceLocation { get; } = identifier.SourceLocation;
	public SourceLocation Extent { get; init; } = identifier.SourceLocation;
	public Token Identifier { get; } = identifier;
	public ImmutableArray<Token> Modifiers { get; } = modifiers.ToImmutableArray();
	public Token? Visibility { get; init; }
	public bool IsOwn { get; init; }
	public ImmutableArray<IDeclarationNode> WrittenMembers { get; } = members.ToImmutableArray();
	
	public ImmutableArray<IDeclarationNode> Members
	{
		get => field.IsDefault ? field = [..WrittenMembers.Where(static member => member is not TemplateNode)] : field;
		set;
	}
	
	public ImmutableArray<TypeParameterNode> TypeParameters { get; init; } = [];
	public SourceLocation? Body { get; init; }
	public Token? LastHeaderToken { get; init; }
	public ImmutableArray<ITypeNode> Traits { get; init; } = [];
	public ImmutableArray<ITypeNode> ConstantTraits { get; init; } = [];
	public bool IsUnion { get; init; }
	public ImmutableArray<AttributeNode> Attributes { get; internal set; } = [];
}

public sealed class FieldNode
(
	Token identifier,
	ITypeNode type,
	IEnumerable<Token> modifiers
) : IDeclarationNode
{
	public Token Identifier { get; } = identifier;
	public ITypeNode Type { get; } = type;
	public ImmutableArray<Token> Modifiers { get; } = modifiers.ToImmutableArray();
	public Token? Visibility { get; init; }
	public Token? WriteVisibility { get; init; }
	public ImmutableArray<AttributeNode> Attributes { get; init; } = [];
	public SourceLocation SourceLocation { get; } = identifier.SourceLocation;
}

public sealed class ConstructorNode
(
	Token keyword,
	IEnumerable<Token> modifiers,
	IEnumerable<ParameterNode> parameters,
	IStatementNode? body,
	SourceLocation sourceLocation
) : IDeclarationNode
{
	public Token Keyword { get; } = keyword;
	public ImmutableArray<Token> Modifiers { get; } = modifiers.ToImmutableArray();
	public Token? Visibility { get; init; }
	public ImmutableArray<ParameterNode> Parameters { get; } = parameters.ToImmutableArray();
	public IStatementNode? Body { get; } = body;
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public Token? Default { get; init; }
}

public sealed class DestructorNode
(
	Token keyword,
	IStatementNode? body,
	SourceLocation sourceLocation
) : IDeclarationNode
{
	public Token Keyword { get; } = keyword;
	public IStatementNode? Body { get; } = body;
	public SourceLocation SourceLocation { get; } = sourceLocation;
}