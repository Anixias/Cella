using System.Collections.Immutable;
using Celvi.Compiler.Projects;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Compiler.Building;

public sealed record BuildResult
(
	bool Succeeded,
	ImmutableArray<ProjectCheck> Projects,
	ImmutableArray<ProjectDiagnostic> ProjectDiagnostics
)
{
	public string? ProgramPath { get; init; }
	public ImmutableArray<string> RequestedProjects { get; init; } = [];
}

public sealed record FileModel
(
	string Path,
	SemanticModel Model,
	FileNode? Syntax = null,
	Documentation? Documentation = null
);

public sealed record EditedFile(string Path, Action<FileModel>? Resolved = null);

public sealed record ProjectCheck
(
	string ProjectPath,
	ImmutableArray<Diagnostic> Diagnostics,
	ImmutableArray<ResolvedFileNode> Files
)
{
	public ImmutableArray<FileModel> Models { get; init; } = [];
	public ImmutableArray<SourceLocation> InactiveCode { get; init; } = [];
	public Documentation? Documentation { get; init; }
	public bool IsBundled { get; init; }
}