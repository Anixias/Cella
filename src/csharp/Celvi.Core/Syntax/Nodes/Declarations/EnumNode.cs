using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class EnumNode
(
	Token identifier,
	IEnumerable<Token> modifiers,
	bool isExternal,
	ITypeNode? tagType,
	IEnumerable<EnumCaseNode> cases,
	IEnumerable<IDeclarationNode> members
) : IDeclarationNode
{
	public SourceLocation SourceLocation { get; } = identifier.SourceLocation;
	public SourceLocation Extent { get; init; } = identifier.SourceLocation;
	public Token Identifier { get; } = identifier;
	public ImmutableArray<Token> Modifiers { get; } = modifiers.ToImmutableArray();
	public Token? Visibility { get; init; }
	public bool IsExternal { get; } = isExternal;
	public bool IsOwn { get; init; }
	public ITypeNode? TagType { get; } = tagType;
	public ImmutableArray<EnumCaseNode> WrittenCases { get; } = cases.ToImmutableArray();
	
	public ImmutableArray<EnumCaseNode> Cases
	{
		get => field.IsDefault ? field = WrittenCases : field;
		set;
	}
	
	public ImmutableArray<IDeclarationNode> WrittenMembers { get; } = members.ToImmutableArray();
	
	public ImmutableArray<IDeclarationNode> Members
	{
		get => field.IsDefault ? field = [..WrittenMembers.Where(static member => member is not TemplateNode)] : field;
		set;
	}
	
	public ImmutableArray<TypeParameterNode> TypeParameters { get; init; } = [];
	public ITypeNode? MatchedType { get; init; }
	public bool IsMatch => MatchedType is not null;
	public ImmutableArray<ITypeNode> Traits { get; init; } = [];
	public ImmutableArray<ITypeNode> ConstantTraits { get; init; } = [];
	public ImmutableArray<AttributeNode> Attributes { get; internal set; } = [];
}

public sealed class EnumCaseNode
(
	Token identifier,
	IEnumerable<FieldNode> payload,
	IEnumerable<IExpressionNode> values,
	Token? elseKeyword
)
{
	public Token Identifier { get; } = identifier;
	public ImmutableArray<FieldNode> Payload { get; } = payload.ToImmutableArray();
	public ImmutableArray<IExpressionNode> Values { get; } = values.ToImmutableArray();
	public Token? Else { get; } = elseKeyword;
	public IExpressionNode? Value => Values.IsEmpty ? null : Values[0];
	public ImmutableArray<AttributeNode> Attributes { get; internal set; } = [];
}