using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Celvi.Compiler.Building;
using Celvi.Compiler.Projects;
using Celvi.Core.Binding;
using Celvi.LanguageServer;

namespace Celvi.ExampleRunner;

internal sealed class ExampleWorker
{
	private const string ProjectFile = "test.celp";
	private static readonly TimeSpan _runTimeout = TimeSpan.FromSeconds(60);
	
	private readonly Dictionary<(string Options, bool ChecksOnly), (Builder Builder, CapturedOutput Output)>
		_builders = [];
	
	public async Task<JsonObject> RunAsync(Example example)
	{
		try
		{
			return await BuildAsync(example);
		}
		catch (Exception exception)
		{
			return Failed(exception.ToString());
		}
	}
	
	public static JsonNode EncodeProject(string text, bool isSolution, IEnumerable<SymbolReference> references) =>
		SemanticTokens.EncodeProject(text,
			SettingKeys.Find(text, isSolution ? CelviSolution.IsSettingPath : CelviProject.IsSettingPath),
			references)["data"]!.DeepClone();
	
	private static JsonObject Failed(string log) => new()
	{
		["built"] = false,
		["log"] = log,
		["diagnostics"] = new JsonArray(),
		["tokens"] = new JsonObject(),
		["runOutput"] = null,
		["runExit"] = null,
		["timedOut"] = false
	};
	
	private async Task<JsonObject> BuildAsync(Example example)
	{
		var projectPath = Path.Combine(example.Directory, ProjectFile);
		if (Compiler.Program.ParseBuild([projectPath, ..example.Options]) is not var (options, _, _))
			return Failed($"Invalid build options: {string.Join(' ', example.Options)}\n");
		
		var (built, output) = await BuildAsync(example, projectPath, options);
		var (checkedBuild, checkOutput) = await BuildAsync(example, projectPath, options with { ChecksOnly = true });
		var tokens = new JsonObject();
		foreach (var model in checkedBuild.Projects.SelectMany(static project => project.Models))
		{
			if (checkOutput.NameInside(model.Path) is not { } name || tokens.ContainsKey(name))
				continue;
			
			if (CelviProject.IsProjectFile(model.Path))
				tokens[name] = EncodeProject(await File.ReadAllTextAsync(model.Path), false, model.Model.References);
			else if (model.Syntax is { } syntax)
				tokens[name] = SemanticTokens.Encode(model.Model.References, syntax)["data"]!.DeepClone();
		}
		
		var result = new JsonObject
		{
			["built"] = built.Succeeded,
			["log"] = output.Log,
			["diagnostics"] = output.Diagnostics,
			["tokens"] = tokens,
			["runOutput"] = null,
			["runExit"] = null,
			["timedOut"] = false
		};
		
		if (built.Succeeded && example.Runs && FindProgram(example.Directory) is { } program)
		{
			var (runOutput, exitCode) = await ExecuteAsync(program, example);
			result["runOutput"] = runOutput;
			result["runExit"] = exitCode;
			result["timedOut"] = exitCode is null;
		}
		
		return result;
	}
	
	private async Task<(BuildResult Result, CapturedOutput Output)> BuildAsync(Example example, string projectPath,
		BuildOptions options)
	{
		var key = (string.Join('\n', example.Options), options.ChecksOnly);
		if (!_builders.TryGetValue(key, out var found))
		{
			var output = new CapturedOutput();
			found = (new Builder(options, output), output);
			_builders[key] = found;
		}
		
		found.Output.Start(example.Directory);
		return (await found.Builder.BuildAsync(projectPath), found.Output);
	}
	
	private static string? FindProgram(string directory)
	{
		var outputs = Path.Combine(directory, "bin");
		return Directory.Exists(outputs)
			? Directory.EnumerateFiles(outputs, "*.exe").Order(StringComparer.Ordinal).FirstOrDefault()
			: null;
	}
	
	private static async Task<(string Output, int? ExitCode)> ExecuteAsync(string program, Example example)
	{
		var start = new ProcessStartInfo(program)
		{
			WorkingDirectory = example.Directory,
			UseShellExecute = false,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8
		};
		
		foreach (var argument in example.Arguments)
			start.ArgumentList.Add(argument);
		
		using var process = Process.Start(start)!;
		var standardOutput = process.StandardOutput.ReadToEndAsync();
		var standardError = process.StandardError.ReadToEndAsync();
		int? exitCode;
		using (var timeout = new CancellationTokenSource(_runTimeout))
		{
			try
			{
				await process.WaitForExitAsync(timeout.Token);
				exitCode = process.ExitCode;
			}
			catch (OperationCanceledException)
			{
				process.Kill(true);
				await process.WaitForExitAsync();
				exitCode = null;
			}
		}
		
		return ((await standardOutput + await standardError).Replace("\r\n", "\n"), exitCode);
	}
}