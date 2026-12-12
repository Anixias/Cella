using Celvi.Compiler.Projects;

namespace Celvi.Compiler.Building;

internal readonly record struct ProjectInfo
(
	string FilePath,
	string Directory,
	string Name,
	CelviProject Project
);