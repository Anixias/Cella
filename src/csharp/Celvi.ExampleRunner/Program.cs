using System.Text.Json;
using System.Text.Json.Nodes;
using Celvi.Compiler;
using Celvi.Compiler.Building;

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
		var examples = JsonSerializer.Deserialize<Example[]>(await File.ReadAllTextAsync(manifestPath),
			JsonSerializerOptions.Web) ?? [];
		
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
		
		await File.WriteAllTextAsync(resultsPath, new JsonArray(results).ToJsonString());
		return 0;
	}
}