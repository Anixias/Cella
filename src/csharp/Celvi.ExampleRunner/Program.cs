using System.Text.Json;
using System.Text.Json.Nodes;
using Celvi.Compiler;
using Celvi.Compiler.Building;
using Celvi.Core.Symbols;
using Celvi.Core.Text;

namespace Celvi.ExampleRunner;

internal static class Program
{
	public static async Task<int> Main(string[] args)
	{
		if (args is not [var manifestPath, var resultsPath])
		{
			Console.WriteLine("Usage: celvi-examples <manifest> <results>");
			return 1;
		}
		
		Installation.UseComponentLibraries();
		var manifest = JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(manifestPath),
			JsonSerializerOptions.Web) ?? new([], []);
		
		var examples = manifest.Examples;
		var results = new JsonNode?[examples.Length];
		var next = -1;
		await Task.WhenAll(Enumerable.Range(0, Environment.ProcessorCount).Select(_ => CompilerThread.Run(async () =>
		{
			var worker = new ExampleWorker();
			for (var index = Interlocked.Increment(ref next);
			     index < examples.Length;
			     index = Interlocked.Increment(ref next))
				results[index] = await worker.RunAsync(examples[index]);
			
			return true;
		})));
		
		await File.WriteAllTextAsync(resultsPath, new JsonObject
		{
			["examples"] = new JsonArray(results),
			["projects"] = new JsonArray([
				..manifest.Projects.Select(static project =>
					ExampleWorker.EncodeProject(project.Text, project.IsSolution, []))
			]),
			["keywords"] = Names(TokenType.KeywordNames),
			["builtIns"] = Names(NativeSymbols.BuiltInNames)
		}.ToJsonString());
		
		return 0;
	}
	
	private static JsonArray Names(IEnumerable<string> names) =>
		new([..names.Order(StringComparer.Ordinal).Select(static name => JsonValue.Create(name))]);
}