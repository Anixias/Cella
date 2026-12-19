using System.Collections.Immutable;
using Celvi.Core.Text;

namespace Celvi.Core.Syntax.Nodes;

public sealed class FileNode(SourceLocation sourceLocation) : IDeclarationNode
{
	public SourceLocation SourceLocation { get; } = sourceLocation;
	public required string FileName { get; init; }
	public required string FullPath { get; init; }
	public required ModuleName ModuleName { get; init; }
	public required ImmutableArray<IDeclarationNode> WrittenDeclarations { get; init; }
	
	public ImmutableArray<IDeclarationNode> Declarations
	{
		get => field.IsDefault
			? field = [..WrittenDeclarations.Where(static declaration => declaration is not TemplateNode)]
			: field;
		set;
	}
	
	public required ImmutableArray<ImportExpression> Imports { get; init; }
	public SourceLocation? ImportCondition { get; init; }
	public IReadOnlySet<IStatementNode> BrokenStatements { get; init; } = ImmutableHashSet<IStatementNode>.Empty;
	public IReadOnlySet<IDeclarationNode> BrokenDeclarations { get; init; } = ImmutableHashSet<IDeclarationNode>.Empty;
	
	public IReadOnlySet<IDeclarationNode> DeclarationsWithSyntaxErrors { get; init; } =
		ImmutableHashSet<IDeclarationNode>.Empty;
	
	public ImmutableArray<Token> DroppedNames { get; init; } = [];
	public ImmutableArray<IncompleteHeaderNode> IncompleteHeaders { get; init; } = [];
	public ImmutableArray<Token> ContextualKeywords { get; init; } = [];
	public ImmutableArray<SourceLocation> InactiveCode { get; init; } = [];
	public ImmutableArray<DocumentationNode> Documentation { get; init; } = [];
	public bool IsExcluded { get; init; }
	public bool HasSyntaxErrors { get; init; }
}