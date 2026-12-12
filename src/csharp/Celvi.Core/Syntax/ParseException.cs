using Celvi.Diagnostics;

namespace Celvi.Core.Syntax;

public sealed class ParseException(Diagnostic diagnostic) : InvalidOperationException(diagnostic.Message)
{
	public Diagnostic Diagnostic { get; } = diagnostic;
	public bool IsNesting { get; init; }
}