using System.Diagnostics;
using Celvi.Compiler.Projects;
using Xunit;

namespace Celvi.Tests;

public sealed class CommandLineTests : IDisposable
{
	private readonly string _directory = TestDirectory.Create("cli");
	
	public void Dispose() => Directory.Delete(_directory, true);
	
	private static CancellationToken Token => TestContext.Current.CancellationToken;
	
	private static string CompilerPath =>
		Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "celvi.exe" : "celvi");
	
	private static async Task<(int ExitCode, string Output)> CelviAsync(string workingDirectory,
		params string[] arguments)
	{
		var start = new ProcessStartInfo(CompilerPath)
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			WorkingDirectory = workingDirectory
		};
		
		foreach (var argument in arguments)
			start.ArgumentList.Add(argument);
		
		using var process = Process.Start(start)!;
		var output = process.StandardOutput.ReadToEndAsync(Token);
		var error = process.StandardError.ReadToEndAsync(Token);
		await process.WaitForExitAsync(Token);
		return (process.ExitCode, (await output + await error).ReplaceLineEndings("\n"));
	}
	
	private string[] ListFiles(string folder) =>
	[
		..Directory.EnumerateFileSystemEntries(Path.Combine(_directory, folder))
			.Select(static path => Path.GetFileName(path))
			.Order(StringComparer.Ordinal)
	];
	
	[Fact]
	public async Task CreatesAndRunsPrograms()
	{
		Assert.Equal((0, "Created 'game'\n"), await CelviAsync(_directory, "new", "game"));
		Assert.Equal(["game.celp", "main.ce"], ListFiles("game"));
		Assert.Equal($"OutputType = \"Executable\"\nCelviVersion = \"{SemanticVersion.Current}\"\n",
			await File.ReadAllTextAsync(Path.Combine(_directory, "game", "game.celp"), Token));
		
		Assert.Equal((0, "Hello, World!\n"), await CelviAsync(Path.Combine(_directory, "game"), "run"));
	}
	
	[Fact]
	public async Task CreatesLibraries()
	{
		Assert.Equal((0, "Created 'physics'\n"),
			await CelviAsync(_directory, "new", "physics", "--lib", "--gitignore"));
		
		Assert.Equal([".gitignore", "physics.ce", "physics.celp"], ListFiles("physics"));
		Assert.Equal("bin/\nobj/\n",
			await File.ReadAllTextAsync(Path.Combine(_directory, "physics", ".gitignore"), Token));
		
		Assert.Equal((1, "'physics' is a library\n"), await CelviAsync(_directory, "run", "physics"));
	}
	
	[Fact]
	public async Task SetsUpTheCurrentFolder()
	{
		var folder = Directory.CreateDirectory(Path.Combine(_directory, "tool")).FullName;
		Assert.Equal((0, "Created 'tool'\n"), await CelviAsync(folder, "new"));
		Assert.Equal(["main.ce", "tool.celp"], ListFiles("tool"));
		Assert.Equal((1, "'tool.celp' already exists\n"), await CelviAsync(folder, "new"));
	}
	
	[Fact]
	public async Task RejectsUnusableProjectNames()
	{
		Directory.CreateDirectory(Path.Combine(_directory, "taken", "inner"));
		Assert.Equal((1, "'my-game' can't be a project name\n"), await CelviAsync(_directory, "new", "my-game"));
		Assert.Equal((1, "'taken' already exists\n"), await CelviAsync(_directory, "new", "taken"));
		Assert.Equal((1, "Unknown option '--shared'\n"), await CelviAsync(_directory, "new", "lib", "--shared"));
	}
	
	[Fact]
	public async Task PassesArgumentsAndExitCodes()
	{
		var folder = Directory.CreateDirectory(Path.Combine(_directory, "echo")).FullName;
		await File.WriteAllTextAsync(Path.Combine(folder, "echo.celp"), "OutputType = \"Executable\"\n", Token);
		await File.WriteAllTextAsync(Path.Combine(folder, "main.ce"), """
		                                                              mod echo
		                                                              
		                                                              ext
		                                                              {
		                                                              	printf: fun(format: cstr, ...) -> i32
		                                                              }
		                                                              
		                                                              main: fun(args: ptr[str], count: usize) -> i32
		                                                              {
		                                                              	for i in 1..count
		                                                              		printf("%.*s\n", i32(args[i].byteLength), args[i].data)
		                                                              
		                                                              	ret 7
		                                                              }
		                                                              
		                                                              """, Token);
		
		Assert.Equal((7, "two words\n--release\n"),
			await CelviAsync(_directory, "run", "echo", "--", "two words", "--release"));
	}
	
	[Fact]
	public async Task RunsOnlyProgramsForThisSystem()
	{
		var other = OperatingSystem.IsWindows() ? "linux-x64" : "windows-x64";
		await CelviAsync(_directory, "new", "game");
		Assert.Equal((1, $"Cannot run '{other}' programs on this system\n"),
			await CelviAsync(_directory, "run", "game", "--target", other));
	}
	
	private async Task<string> WriteProjectAsync(string name, string settings, string value = "0")
	{
		var folder = Directory.CreateDirectory(Path.Combine(_directory, name)).FullName;
		var path = Path.Combine(folder, $"{name}.celp");
		await File.WriteAllTextAsync(path, settings, Token);
		await File.WriteAllTextAsync(Path.Combine(folder, "main.ce"), $"mod {name}\n\nmain: fun -> i32 => {value}\n",
			Token);
		
		return path;
	}
	
	private static string Settings(string outputType, params string[] references) =>
		$"OutputType = \"{outputType}\"\nStandardLibrary = \"None\"\n" + string.Concat(references.Select(static name =>
			$"\n[[ProjectReferences]]\nPath = '../{name}/{name}.celp'\n"));
	
	private Task WriteSolutionAsync(string text) =>
		File.WriteAllTextAsync(Path.Combine(_directory, "All.cels"), text, Token);
	
	private static string[] NamesOf(string output) =>
	[
		..output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(static line => line.Split(" -> ")[0])
	];
	
	[Fact]
	public async Task BuildsTheProjectsOfASolution()
	{
		await WriteProjectAsync("app", Settings("Executable", "lib"), "3");
		await WriteProjectAsync("lib", Settings("StaticLibrary"));
		await WriteProjectAsync("unlisted", Settings("Executable"), "true");
		await WriteSolutionAsync("Projects = ['app/app.celp']\n");
		
		var (exitCode, output) = await CelviAsync(_directory, "build");
		Assert.Equal(0, exitCode);
		Assert.Equal(["lib", "app"], NamesOf(output));
		Assert.Equal((3, ""), await CelviAsync(_directory, "run"));
		Assert.Equal((3, ""), await CelviAsync(Path.Combine(_directory, "lib"), "run", "../All.cels"));
		Assert.Equal(1, (await CelviAsync(_directory, "build", "unlisted")).ExitCode);
		
		await WriteSolutionAsync("Projects = []\n");
		Assert.Equal((1, "No projects found in '.'\n"), await CelviAsync(_directory, "build"));
	}
	
	[Fact]
	public async Task ReportsSolutionProblems()
	{
		await WriteProjectAsync("app", Settings("Executable"), "true");
		var solution = Path.Combine(_directory, "All.cels");
		await WriteSolutionAsync(
			"Name = \"all\"\nProjects = [\n\t'missing.celp',\n\t'app',\n\t'app/main.ce',\n\t'app/app.celp',\n]\n");
		
		var (exitCode, output) = await CelviAsync(_directory, "build");
		Assert.Equal(1, exitCode);
		Assert.StartsWith($"{solution}: Unknown setting 'Name'\n" +
		                  $"{solution}:3: Project 'missing.celp' not found\n" +
		                  $"{solution}:4: Project 'app' not found\n" +
		                  $"{solution}:5: 'app/main.ce' is not a project file\n", output);
		
		Assert.Contains("Cannot convert type 'bool' to 'i32'", output);
		
		await WriteSolutionAsync("Projects = 'app/app.celp'\n");
		Assert.Equal((1, $"{solution}: 'Projects' must be a list of strings\n"), await CelviAsync(_directory, "build"));
		
		await WriteSolutionAsync("Projects = [\n");
		Assert.Equal((1, $"{solution}:2: Expected a value\n"), await CelviAsync(_directory, "build"));
		
		var other = Path.Combine(_directory, "Other.cels");
		await File.WriteAllTextAsync(other, "Projects = ['app/app.celp']\n", Token);
		var shared = $"{solution}: Cannot share a directory with 'Other.cels'\n" +
		             $"{other}: Cannot share a directory with 'All.cels'\n";
		
		Assert.Equal((1, shared), await CelviAsync(_directory, "build"));
		Assert.Equal((1, shared), await CelviAsync(_directory, "build", "Other.cels"));
	}
	
	[Fact]
	public async Task AddsNewProjectsToTheSolution()
	{
		var solution = Path.Combine(_directory, "All.cels");
		await WriteSolutionAsync("Projects = [\n]\n");
		Assert.Equal((0, "Created 'game'\nAdded 'game' to 'All.cels'\n"), await CelviAsync(_directory, "new", "game"));
		Assert.Equal((0, "Created 'gen'\nAdded 'gen' to 'All.cels'\n"),
			await CelviAsync(_directory, "new", Path.Combine("tools", "gen")));
		
		Assert.Equal("Projects = [\n\t'game/game.celp',\n\t'tools/gen/gen.celp',\n]\n",
			await File.ReadAllTextAsync(solution, Token));
		
		await WriteSolutionAsync("Projects = ['late/late.celp'");
		Assert.Equal((1, "'All.cels': Can't change 'Projects' in this file\n"),
			await CelviAsync(_directory, "new", "late"));
		
		Assert.False(Directory.Exists(Path.Combine(_directory, "late")));
	}
	
	[Fact]
	public async Task ReportsProjectProblemsInsteadOfRunning()
	{
		var broken = await WriteProjectAsync("broken", "OutputType =\n");
		Assert.Equal((1, $"{broken}:1: Expected a value\n"), await CelviAsync(_directory, "run", "broken"));
		
		foreach (var (name, other) in new[] { ("first", "second"), ("second", "first") })
			await WriteProjectAsync(name, "OutputType = \"StaticLibrary\"\nStandardLibrary = \"None\"\n\n" +
			                              $"[[ProjectReferences]]\nPath = '../{other}/{other}.celp'\n");
		
		const string cycle = "Project references form a cycle: first.celp -> second.celp -> first.celp\n";
		var project = Path.Combine("first", "first.celp");
		Assert.Equal((1, cycle), await CelviAsync(_directory, "run", project));
		Assert.Equal((1, cycle), await CelviAsync(_directory, "build", project, "--entry", "first.main"));
	}
	
	[Fact]
	public async Task AsksWhichProgramToRun()
	{
		await CelviAsync(_directory, "new", "first");
		await CelviAsync(_directory, "new", "second");
		var programs = $"'{Path.Combine("first", "first.celp")}', '{Path.Combine("second", "second.celp")}'";
		Assert.Equal((1, $"'.' has several programs: {programs}\n"), await CelviAsync(_directory, "run"));
	}
}