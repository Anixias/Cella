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
	
	private async Task WriteFilesAsync(string folder, params (string Name, string Text)[] files)
	{
		Directory.CreateDirectory(Path.Combine(_directory, folder));
		foreach (var (name, text) in files)
			await File.WriteAllTextAsync(Path.Combine(_directory, folder, name), text.ReplaceLineEndings("\n"), Token);
	}
	
	private Task<string> ReadPageAsync(string page) =>
		File.ReadAllTextAsync(Path.Combine(_directory, "shapes", "bin", "docs", "shapes", page), Token);
	
	[Fact]
	public async Task WritesReferencePages()
	{
		await WriteFilesAsync("shapes",
			("shapes.celp", "OutputType = \"StaticLibrary\"\n"),
			("doc.ce", "/// Shapes and their sizes. Start with @[Circle].\nmod shapes\n"),
			("shapes.windows.ce", "mod shapes\n\nuse when windows\n\n/// The folder for shapes.\n" +
			                      "folder: pub fun() -> str => \"shapes\"\n\n/// The drive letter.\n" +
			                      "drive: pub fun() -> str => \"C\"\n"),
			("shapes.linux.ce", "mod shapes\n\nuse when linux\n\n/// The folder for shapes.\n" +
			                    "folder: pub fun() -> str => \"shapes\"\n"),
			("shapes.ce", """
			              mod shapes
			              
			              use std.containers.List
			              
			              /// How many sides a triangle has.
			              sides: pub const i32 = 3
			              
			              /// A circle. Keep several in a @[List].
			              Circle: pub rec impl Measured
			              {
			              	/// The distance from the center to the edge.
			              	radius: pvt set f32
			              	scale: pvt f32
			              	
			              	/// Makes a circle.
			              	new: op(radius: f32)
			              	{
			              		self.radius = radius
			              	}
			              	
			              	/// Grows the circle by @[amount].
			              	///
			              	/// @amount How much to add to @[radius].
			              	grow: fun(mut self, amount: f32 = 1.0)
			              	{
			              		self.radius += amount
			              	}
			              	
			              	grow: fun(mut self, other: Circle)
			              	{
			              		self.radius += other.radius
			              	}
			              	
			              	area: get(self) -> f32 => self.radius * self.radius * 3.0
			              }
			              
			              /// A shape with an area.
			              Measured: pub trait
			              {
			              	/// The area inside the shape.
			              	area: get(self) -> f32
			              }
			              
			              /// Two values side by side.
			              Pair[T]: pub rec
			              {
			              	first: T
			              	second: T
			              }
			              
			              Pair[T: copy]: impl
			              {
			              	/// Swaps @[first] and @[second].
			              	swap: fun(mut self)
			              	{
			              		val first = self.first
			              		self.first = self.second
			              		self.second = first
			              	}
			              }
			              
			              List[T]: pub impl
			              {
			              	/// The number of elements, as an @[i32].
			              	size: fun(self) -> i32 => i32(self.count)
			              }
			              """));
		
		Assert.Equal((0, $"Documentation -> {Path.Combine("bin", "docs")}\n"),
			await CelviAsync(Path.Combine(_directory, "shapes"), "docs", "--target", "windows-x64-gnu", "--target",
				"linux-x64"));
		
		Assert.Equal(["Circle.md", "List.md", "Measured.md", "Pair.md", "index.md"],
			ListFiles(Path.Combine("shapes", "bin", "docs", "shapes")));
		
		Assert.Equal("# shapes\n- [shapes](shapes/index.md): mod\n- [Circle](shapes/Circle.md): rec\n" +
		             "- [List](shapes/List.md): impl\n- [Measured](shapes/Measured.md): trait\n" +
		             "- [Pair](shapes/Pair.md): rec\n",
			await File.ReadAllTextAsync(Path.Combine(_directory, "shapes", "bin", "docs", "index.md"), Token));
		
		Assert.Equal("""
		             # shapes
		             
		             Shapes and their sizes. Start with [`Circle`](Circle.md).
		             
		             | Records | |
		             |---|---|
		             | [`Circle`](Circle.md) | A circle. Keep several in a [`List`](celvi-std:std/containers/List). |
		             | [`Pair[T]`](Pair.md) | Two values side by side. |
		             
		             | Traits | |
		             |---|---|
		             | [`Measured`](Measured.md) | A shape with an area. |
		             
		             | Extensions | |
		             |---|---|
		             | [`List`](List.md) |  |
		             
		             | Constants | |
		             |---|---|
		             | [`sides`](#sides) | How many sides a triangle has. |
		             
		             | Functions | |
		             |---|---|
		             | [`drive`](#drive) (Windows) | The drive letter. |
		             | [`folder`](#folder) | The folder for shapes. |
		             
		             ## Constants
		             
		             ### `sides`
		             
		             ```celvi signature tokens=0:5:variable.declaration.readonly.static,13:3:keyword.defaultLibrary
		             sides: const i32
		             ```
		             
		             How many sides a triangle has.
		             
		             ## Functions
		             
		             ### `drive`
		             
		             ```celvi signature tokens=0:5:function.declaration,16:3:keyword.defaultLibrary
		             drive: fun() -> str
		             ```
		             
		             **Windows**
		             
		             The drive letter.
		             
		             ### `folder`
		             
		             ```celvi signature tokens=0:6:function.declaration,17:3:keyword.defaultLibrary
		             folder: fun() -> str
		             ```
		             
		             The folder for shapes.
		             
		             """.ReplaceLineEndings("\n"), await ReadPageAsync("index.md"));
		
		Assert.Equal("""
		             # Circle
		             
		             ```celvi signature tokens=0:6:struct.declaration,8:3:keyword,12:4:keyword,17:8:interface
		             Circle: rec impl Measured
		             ```
		             
		             A circle. Keep several in a [`List`](celvi-std:std/containers/List).
		             
		             | Constructors | |
		             |---|---|
		             | [`new`](#new) | Makes a circle. |
		             
		             | Fields | |
		             |---|---|
		             | [`radius`](#radius) | The distance from the center to the edge. |
		             
		             | Properties | |
		             |---|---|
		             | [`area`](#area) | The area inside the shape. |
		             
		             | Methods | |
		             |---|---|
		             | [`grow`](#grow) | Grows the circle by `amount`. |
		             
		             | Traits | |
		             |---|---|
		             | [`Measured`](Measured.md) |  |
		             
		             ## Constructors
		             
		             ### `new`
		             
		             ```celvi signature tokens=5:2:keyword,8:6:parameter.declaration,16:3:keyword.defaultLibrary
		             new: op(radius: f32)
		             ```
		             
		             Makes a circle.
		             
		             ## Fields
		             
		             ### `radius`
		             
		             ```celvi signature tokens=0:6:property.declaration,8:3:keyword,12:3:keyword,16:3:keyword.defaultLibrary
		             radius: pvt set f32
		             ```
		             
		             The distance from the center to the edge.
		             
		             ## Properties
		             
		             ### `area`
		             
		             ```celvi signature tokens=0:4:property.declaration.accessor,6:3:keyword,19:3:keyword.defaultLibrary
		             area: get(self) -> f32
		             ```
		             
		             The area inside the shape.
		             
		             ## Methods
		             
		             ### `grow`
		             
		             ```celvi signature tokens=0:4:method.declaration,20:6:parameter.declaration,28:3:keyword.defaultLibrary
		             grow: fun(mut self, amount: f32 = 1.0)
		             ```
		             
		             Grows the circle by `amount`.
		             
		             **Parameters**
		             
		             - `amount`: How much to add to [`radius`](#radius).
		             
		             ```celvi signature tokens=0:4:method.declaration,20:5:parameter.declaration,27:6:struct
		             grow: fun(mut self, other: Circle)
		             ```
		             
		             """.ReplaceLineEndings("\n"), await ReadPageAsync("Circle.md"));
		
		Assert.Contains("swap: fun(mut self)\n```\n\nWhen `T: copy`\n", await ReadPageAsync("Pair.md"));
		Assert.Contains("| [`Circle`](Circle.md) |  |\n", await ReadPageAsync("Measured.md"));
		Assert.Equal($"CelviVersion = \"{SemanticVersion.Current}\"\n",
			await File.ReadAllTextAsync(Path.Combine(_directory, "shapes", "bin", "docs", "docs.toml"), Token));
	}
	
	[Fact]
	public async Task ListsEnumsAndUnions()
	{
		await WriteFilesAsync("notes",
			("notes.celp", "OutputType = \"StaticLibrary\"\n"),
			("notes.ce", "mod notes\n\nReading[T: copy]: pub enum\n{\n\tnone\n\tsome(value: T)\n}\n\n" +
			             "Sample: pub union\n{\n\tbits: u32\n\tvalue: f32\n}\n"));
		
		Assert.Equal(0, (await CelviAsync(Path.Combine(_directory, "notes"), "docs")).ExitCode);
		Assert.Equal("# notes\n- [notes](notes/index.md): mod\n- [Reading](notes/Reading.md): enum\n" +
		             "- [Sample](notes/Sample.md): union\n",
			await File.ReadAllTextAsync(Path.Combine(_directory, "notes", "bin", "docs", "index.md"), Token));
		
		Assert.Equal("# notes\n\n| Enums | |\n|---|---|\n| [`Reading[T]`](Reading.md) |  |\n\n" +
		             "| Unions | |\n|---|---|\n| [`Sample`](Sample.md) |  |\n",
			await File.ReadAllTextAsync(Path.Combine(_directory, "notes", "bin", "docs", "notes", "index.md"), Token));
	}
	
	[Fact]
	public async Task DescribesASharedModuleOnce()
	{
		await WriteFilesAsync(Path.Combine("shared", "core"),
			("core.celp", "OutputType = \"StaticLibrary\"\n"),
			("doc.ce", "/// Shared values.\nmod shared\n"),
			("one.ce", "mod shared\n\n/// One.\none: pub const i32 = 1\n"));
		
		await WriteFilesAsync(Path.Combine("shared", "extra"),
			("extra.celp", "OutputType = \"StaticLibrary\"\n\n[[ProjectReferences]]\nPath = '../core/core.celp'\n"),
			("two.ce", "mod shared\n\n/// Two.\ntwo: pub const i32 = 2\n"));
		
		Assert.Equal(0, (await CelviAsync(Path.Combine(_directory, "shared"), "docs")).ExitCode);
		var page = await File.ReadAllTextAsync(Path.Combine(_directory, "shared", "bin", "docs", "shared", "index.md"),
			Token);
		
		Assert.StartsWith("# shared\n\nShared values.\n\n|", page);
		Assert.Equal(page.IndexOf("Shared values.", StringComparison.Ordinal),
			page.LastIndexOf("Shared values.", StringComparison.Ordinal));
	}
	
	[Fact]
	public async Task RebuildsOnlyWhenAsked()
	{
		await WriteFilesAsync("notes",
			("notes.celp", "OutputType = \"StaticLibrary\"\n"),
			("notes.ce", "mod notes\n\n/// The longest note.\nlength: pub const i32 = 3\n"));
		
		var folder = Path.Combine(_directory, "notes");
		var old = Path.Combine(folder, "bin", "docs", "old.md");
		Assert.Equal(0, (await CelviAsync(folder, "docs")).ExitCode);
		await File.WriteAllTextAsync(old, "# old\n", Token);
		Assert.Equal(0, (await CelviAsync(folder, "docs")).ExitCode);
		Assert.True(File.Exists(old));
		
		Assert.Equal(0, (await CelviAsync(folder, "docs", "--rebuild")).ExitCode);
		Assert.False(File.Exists(old));
		Assert.Equal(["docs.toml", "index.md", "notes"], ListFiles(Path.Combine("notes", "bin", "docs")));
		
		Assert.Equal((1, "'.' holds files that aren't documentation\n"),
			await CelviAsync(folder, "docs", "--rebuild", "--output", "."));
		
		Assert.True(File.Exists(Path.Combine(folder, "notes.ce")));
	}
	
	[Fact]
	public async Task FailsOnDocumentationProblems()
	{
		await WriteFilesAsync("notes",
			("notes.celp", "OutputType = \"StaticLibrary\"\n"),
			("notes.ce", "mod notes\n\n/// See @[Nope].\nlength: pub const i32 = 3\n"));
		
		var (exitCode, output) = await CelviAsync(Path.Combine(_directory, "notes"), "docs", "--output", "pages");
		Assert.Equal(1, exitCode);
		Assert.Contains("'Nope' not found", output);
		Assert.Equal(["docs.toml", "index.md", "notes"], ListFiles(Path.Combine("notes", "pages")));
	}
	
	[Fact]
	public async Task RejectsDocumentationArguments()
	{
		Assert.Equal((1, "Expected a folder after '--output'\n"), await CelviAsync(_directory, "docs", "--output"));
		Assert.Equal((1, "'--output' is given more than once\n"),
			await CelviAsync(_directory, "docs", "--output", "a", "--output", "b"));
		
		Assert.Equal((1, "Unknown target 'mars'\n"), await CelviAsync(_directory, "docs", "--target", "mars"));
		Assert.Equal((1, "Unknown option '--release'\n"), await CelviAsync(_directory, "docs", "--release"));
		Assert.Equal((1, "Unexpected argument 'b'\n"), await CelviAsync(_directory, "docs", "a", "b"));
	}
}