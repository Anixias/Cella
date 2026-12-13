using System.Collections.Immutable;
using Celvi.Compiler.Projects;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Nodes;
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

public sealed record ProjectCheck
(
	string ProjectPath,
	ImmutableArray<Diagnostic> Diagnostics,
	ImmutableArray<ResolvedFileNode> Files
)
{
	public Lazy<SemanticModel>? Model { get; init; }
	public ImmutableArray<SourceLocation> InactiveCode { get; init; } = [];
}