namespace Celvi.ExampleRunner;

internal sealed record Example(string Directory, string[] Options, string[] Arguments, bool Runs);
internal sealed record ProjectText(string Text, bool IsSolution);
internal sealed record Manifest(Example[] Examples, ProjectText[] Projects);