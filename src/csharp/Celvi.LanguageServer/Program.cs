using Celvi.Compiler;

namespace Celvi.LanguageServer;

internal static class Program
{
	public static async Task<int> Main(string[] args)
	{
		Installation.UseComponentLibraries();
		var output = Console.OpenStandardOutput();
		Console.SetOut(Console.Error);
		var standardLibrary = args is ["--std", var directory] ? Path.GetFullPath(directory) : null;
		return await new Server(Console.OpenStandardInput(), output, standardLibrary).RunAsync();
	}
}