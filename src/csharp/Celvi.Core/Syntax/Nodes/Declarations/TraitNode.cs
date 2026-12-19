using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class TraitNode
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
	public ImmutableArray<IDeclarationNode> WrittenMembers { get; } = members.ToImmutableArray();
	
	public ImmutableArray<IDeclarationNode> Members
	{
		get => field.IsDefault ? field = [..WrittenMembers.Where(static member => member is not TemplateNode)] : field;
		set;
	}
	
	public ImmutableArray<TypeParameterNode> TypeParameters { get; init; } = [];
	public TypeParameterNode Requirements { get; init; } = new(identifier, [], [], []);
	public ImmutableArray<TemplateNode> RequirementTemplates { get; init; } = [];
}