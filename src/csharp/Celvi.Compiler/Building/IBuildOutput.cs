using Celvi.Diagnostics;

namespace Celvi.Compiler.Building;

public interface IBuildOutput
{
	void WriteLine(string text);
	void WriteError(string text);
	void Report(IEnumerable<Diagnostic> diagnostics);
	
	void ReportOutput(string projectName, string outputPath)
	{
	}
}