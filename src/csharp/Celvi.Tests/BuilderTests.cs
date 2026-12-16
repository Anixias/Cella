using System.Collections;
using System.Diagnostics;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Celvi.Compiler;
using Celvi.Compiler.Building;
using Celvi.Compiler.Projects;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Operations;
using Celvi.Core.CodeGen;
using Celvi.Core.Symbols;
using Celvi.Diagnostics;
using Xunit;

namespace Celvi.Tests;

public sealed class BuilderTests : IDisposable
{
	private const string ValidSource = "mod test\n\nmain: fun -> i32 => 0\n";
	private const string InvalidSource = "mod test\n\nmain: fun -> i32 => true\n";
	
	private const string LibrarySource = """
	                                     mod lib
	                                     
	                                     Shape: pub trait
	                                     {
	                                     	area: fun(self) -> i32
	                                     }
	                                     
	                                     box[T]: pub rec
	                                     {
	                                     	value: T
	                                     }
	                                     
	                                     Square: pub rec impl Shape
	                                     {
	                                     	side: i32
	                                     
	                                     	area: fun(self) -> i32 => self.side * self.side
	                                     }
	                                     
	                                     total[T: Shape]: pub fun(shape: imm[T]) -> i32 => shape.area()
	                                     
	                                     """;
	
	private const string ProgramSource = """
	                                     mod test
	                                     
	                                     use lib
	                                     
	                                     Named: trait
	                                     {
	                                     	code: fun(self) -> i32
	                                     }
	                                     
	                                     Circle: rec impl lib.Shape
	                                     {
	                                     	radius: i32
	                                     
	                                     	area: fun(self) -> i32 => 3 * self.radius * self.radius
	                                     	+: op(a: Circle, b: Circle) -> Circle => Circle(a.radius + b.radius)
	                                     }
	                                     
	                                     i32: impl Named
	                                     {
	                                     	code: fun(self) -> i32 => self
	                                     }
	                                     
	                                     i32: impl
	                                     {
	                                     	twice: fun(self) -> i32 => self * 2
	                                     }
	                                     
	                                     main: fun -> i32
	                                     {
	                                     	val held = lib.box[Circle](Circle(2))
	                                     	val sum = Circle(1) + Circle(2)
	                                     	val number: i32 = 4
	                                     	val square = lib.Square(3)
	                                     	ret lib.total(@held.value) + lib.total(@square) + number.code() + number.twice() + sum.radius
	                                     }
	                                     
	                                     """;
	
	private readonly string _directory = TestDirectory.Create("builder");
	
	private sealed class RecordingOutput : IBuildOutput
	{
		public List<string> Lines { get; } = [];
		public List<Diagnostic> Diagnostics { get; } = [];
		
		public void WriteLine(string text) => Lines.Add(text);
		public void WriteError(string text) => Lines.Add(text);
		public void Report(IEnumerable<Diagnostic> diagnostics) => Diagnostics.AddRange(diagnostics);
		
		public void ReportOutput(string projectName, string outputPath) => Outputs.Add((projectName, outputPath));
		
		public List<(string Project, string Path)> Outputs { get; } = [];
	}
	
	public void Dispose() => Directory.Delete(_directory, true);
	
	private static CancellationToken Token => TestContext.Current.CancellationToken;
	
	private string SourcePath => Path.Combine(_directory, "main.ce");
	private string LibraryPath => Path.Combine(_directory, "lib", "lib.ce");
	private string ProgramPath => Path.Combine(_directory, "app", "main.ce");
	
	private static Builder CreateBuilder(IBuildOutput output) => new(new BuildOptions
	{
		Target = TargetTriple.FromHost().WithDefaultAbi(),
		ChecksOnly = true
	}, output);
	
	private Task<BuildResult> CheckAsync(Builder builder, IReadOnlyDictionary<string, string>? unsavedFiles = null) =>
		CompilerThread.Run(() => builder.BuildAsync(_directory, unsavedFiles, Token));
	
	private async Task<(BuildResult Result, string Output, List<(string Project, string Path)> Outputs)>
		BuildProgramAsync(OptimizeMode optimizeMode = OptimizeMode.Debug)
	{
		var output = new RecordingOutput();
		var builder = new Builder(new BuildOptions
		{
			Target = TargetTriple.FromHost().WithDefaultAbi(),
			OptimizeMode = optimizeMode
		}, output);
		
		var result = await CompilerThread.Run(() =>
			builder.BuildAsync(Path.Combine(_directory, "app", "test.celp"), null, Token));
		
		return (result, string.Join('\n', output.Lines.Concat(output.Diagnostics.Select(static d => d.Message))),
			output.Outputs);
	}
	
	[Fact]
	public async Task BuildsUserProjectsNamedStdInPlace()
	{
		Directory.CreateDirectory(Path.Combine(_directory, "std"));
		Directory.CreateDirectory(Path.Combine(_directory, "app"));
		await File.WriteAllTextAsync(Path.Combine(_directory, "std", "std.celp"), OptedOut("StaticLibrary"), Token);
		await File.WriteAllTextAsync(Path.Combine(_directory, "std", "std.ce"),
			"mod mine\n\nvalue: pub fun -> i32 => 0\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "app", "test.celp"),
			OptedOut("Executable") + "\n[[ProjectReferences]]\nPath = '../std/std.celp'\n", Token);
		
		await File.WriteAllTextAsync(ProgramPath, "mod test\n\nuse mine\n\nmain: fun -> i32 => mine.value()\n", Token);
		var (result, output, _) = await BuildProgramAsync();
		Assert.True(result.Succeeded, output);
		Assert.NotEmpty(Directory.GetFiles(Path.Combine(_directory, "std", "bin")));
		Assert.False(Directory.Exists(Path.Combine(_directory, "app", "obj", "std")));
	}
	
	[Theory]
	[InlineData("core")]
	[InlineData("os")]
	public async Task BuildsUserProjectsNamedLikeStandardLibraryProjects(string name)
	{
		Directory.CreateDirectory(Path.Combine(_directory, name));
		Directory.CreateDirectory(Path.Combine(_directory, "app"));
		await File.WriteAllTextAsync(Path.Combine(_directory, name, $"{name}.celp"),
			"OutputType = \"StaticLibrary\"\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, name, "lib.ce"),
			"mod mine\n\nvalue: pub fun -> i32 => 0\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "app", "test.celp"),
			$"OutputType = \"Executable\"\n\n[[ProjectReferences]]\nPath = '../{name}/{name}.celp'\n", Token);
		
		await File.WriteAllTextAsync(ProgramPath, "mod test\n\nuse mine\n\nmain: fun -> i32 => mine.value()\n", Token);
		var (result, output, _) = await BuildProgramAsync();
		Assert.True(result.Succeeded, output);
	}
	
	[Theory]
	[InlineData(OptimizeMode.Debug)]
	[InlineData(OptimizeMode.Release)]
	public async Task BuildsTheStandardLibraryIntoTheProgram(OptimizeMode optimizeMode)
	{
		Directory.CreateDirectory(Path.Combine(_directory, "app"));
		await File.WriteAllTextAsync(Path.Combine(_directory, "app", "test.celp"), "OutputType = \"Executable\"\n",
			Token);
		
		await File.WriteAllTextAsync(ProgramPath, ValidSource, Token);
		var (result, output, outputs) = await BuildProgramAsync(optimizeMode);
		Assert.True(result.Succeeded, output);
		var (project, path) = Assert.Single(outputs);
		Assert.Equal("test", project);
		Assert.Equal(Path.Combine(_directory, "app", "bin"), Path.GetDirectoryName(path));
		var bundled = Directory.GetDirectories(Path.Combine(_directory, "app", "obj", "std"));
		Assert.NotEmpty(bundled);
		Assert.All(bundled, static project => Assert.NotEmpty(Directory.GetFiles(Path.Combine(project, "bin"))));
		Assert.DoesNotContain(
			Directory.EnumerateDirectories(Path.Combine(AppContext.BaseDirectory, "lib", "std"), "*",
				SearchOption.AllDirectories), static directory => Path.GetFileName(directory) is "bin" or "obj");
	}
	
	[Theory]
	[InlineData(OptimizeMode.Debug)]
	[InlineData(OptimizeMode.Release)]
	public async Task BuildsCoreProgramsWithoutHooks(OptimizeMode optimizeMode)
	{
		Directory.CreateDirectory(Path.Combine(_directory, "app"));
		await File.WriteAllTextAsync(Path.Combine(_directory, "app", "test.celp"),
			"OutputType = \"Executable\"\nStandardLibrary = \"Core\"\n", Token);
		
		await File.WriteAllTextAsync(ProgramPath, ValidSource, Token);
		var (result, output, _) = await BuildProgramAsync(optimizeMode);
		Assert.True(result.Succeeded, output);
	}
	
	[Theory]
	[InlineData("windows-x64")]
	[InlineData("windows-x64-gnu")]
	[InlineData("linux-x64")]
	public async Task LinksTheStandardLibraryForEveryTarget(string target)
	{
		var directory = Path.Combine(_directory, "app's linked dir");
		var project = Path.Combine(directory, "test.celp");
		Directory.CreateDirectory(directory);
		await File.WriteAllTextAsync(project, "OutputType = \"Executable\"\n", Token);
		await File.WriteAllTextAsync(Path.Combine(directory, "main.ce"), ValidSource, Token);
		var output = new RecordingOutput();
		var builder = new Builder(new BuildOptions { Target = TargetTriple.Parse(target)!.Value.WithDefaultAbi() },
			output);
		
		var result = await CompilerThread.Run(() => builder.BuildAsync(project, null, Token));
		Assert.True(result.Succeeded,
			string.Join('\n', output.Lines.Concat(output.Diagnostics.Select(static d => d.Message))));
		
		var (_, path) = Assert.Single(output.Outputs);
		Assert.True(File.Exists(path), path);
	}
	
	[Fact]
	public async Task LinksLibrariesInDeclarationOrder()
	{
		string[] libraries = ["winmm", "user32", "ole32", "gdi32", "advapi32", "ws2_32", "shell32", "imm32"];
		string[] functions =
		[
			"timeGetTime: fun -> u32", "GetDesktopWindow: fun -> ptr", "CoUninitialize: fun", "GdiFlush: fun -> i32",
			"RevertToSelf: fun -> i32", "WSAGetLastError: fun -> i32", "InitNetworkAddressControl: fun -> i32",
			"ImmDisableIME: fun(thread: u32) -> i32"
		];
		
		var declarations = libraries.Zip(functions,
			static (library, function) => $"ext(\"{library}\") {{ {function} }}\n");
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "test.celp"), OptedOut("Executable"), Token);
		await File.WriteAllTextAsync(SourcePath, $$"""
		                                           mod test
		                                           
		                                           {{string.Concat(declarations)}}
		                                           main: fun -> i32
		                                           {
		                                           	timeGetTime()
		                                           	GetDesktopWindow()
		                                           	CoUninitialize()
		                                           	GdiFlush()
		                                           	RevertToSelf()
		                                           	WSAGetLastError()
		                                           	InitNetworkAddressControl()
		                                           	ImmDisableIME(0)
		                                           	ret 0
		                                           }
		                                           
		                                           """, Token);
		
		var output = new RecordingOutput();
		var builder = new Builder(new BuildOptions
		{
			Target = TargetTriple.Parse("windows-x64-gnu")!.Value.WithDefaultAbi(),
			Verbose = true
		}, output);
		
		var result = await CompilerThread.Run(() => builder.BuildAsync(_directory, null, Token));
		Assert.True(result.Succeeded,
			string.Join('\n', output.Lines.Concat(output.Diagnostics.Select(static d => d.Message))));
		
		var arguments = Assert.Single(output.Lines, static line => line.StartsWith("Linker starting")).Split(' ');
		Assert.Equal(libraries, arguments
			.Select(static argument => argument.TrimStart('-').TrimStart('l'))
			.Where(libraries.Contains)
			.Take(libraries.Length));
	}
	
	[Fact]
	public async Task ReportsNothingFromTheStandardLibrary()
	{
		Directory.CreateDirectory(Path.Combine(_directory, "app"));
		await File.WriteAllTextAsync(Path.Combine(_directory, "app", "test.celp"), "OutputType = \"Executable\"\n",
			Token);
		
		await File.WriteAllTextAsync(ProgramPath, "mod test\n\nunused: fun -> i32 => 0\n\nmain: fun -> i32 => 0\n",
			Token);
		
		var output = new RecordingOutput();
		var result = await CheckAsync(CreateBuilder(output));
		var standardLibrary = Path.Combine(AppContext.BaseDirectory, "lib", "std") + Path.DirectorySeparatorChar;
		Assert.True(result.Succeeded);
		var reported = Assert.Single(output.Diagnostics);
		Assert.Equal(ProgramPath, reported.SourceLocation.Source.FilePath);
		var checks = result.Projects.Where(check => check.ProjectPath.StartsWith(standardLibrary,
			StringComparison.OrdinalIgnoreCase)).ToList();
		
		Assert.NotEmpty(checks);
		Assert.All(checks, static check => Assert.Empty(check.Diagnostics));
	}
	
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ReportsStandardLibraryErrors(bool checksOnly)
	{
		var bundled = Path.Combine(_directory, "std");
		var source = Path.Combine(AppContext.BaseDirectory, "lib", "std");
		foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
		{
			var copy = Path.Combine(bundled, Path.GetRelativePath(source, file));
			Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
			File.Copy(file, copy);
		}
		
		await File.WriteAllTextAsync(Path.Combine(bundled, "core", "broken.ce"),
			"mod std\n\nunused: fun -> i32 => 0\n\nbroken: fun => missing()\n", Token);
		
		var project = Path.Combine(_directory, "app", "test.celp");
		Directory.CreateDirectory(Path.GetDirectoryName(project)!);
		await File.WriteAllTextAsync(project, "OutputType = \"Executable\"\n", Token);
		await File.WriteAllTextAsync(ProgramPath, ValidSource, Token);
		var output = new RecordingOutput();
		var builder = new Builder(new BuildOptions
		{
			Target = TargetTriple.FromHost().WithDefaultAbi(),
			ChecksOnly = checksOnly
		}, output)
		{
			BundledDirectory = bundled
		};
		
		var result = await CompilerThread.Run(() => builder.BuildAsync(project, null, Token));
		Assert.False(result.Succeeded);
		var problem = Assert.Single(result.ProjectDiagnostics);
		Assert.Equal($"Standard library in '{bundled}' has errors", problem.Message);
		Assert.Equal([project], problem.Projects, StringComparer.OrdinalIgnoreCase);
		Assert.Equal([problem.Text], output.Lines);
		var error = Assert.Single(output.Diagnostics);
		Assert.Equal("Symbol 'missing' not found in this scope", error.Message);
		Assert.Equal(Path.Combine(bundled, "core", "broken.ce"), error.SourceLocation.Source.FilePath,
			StringComparer.OrdinalIgnoreCase);
		
		if (checksOnly)
			Assert.Equal([error], result.Projects.SelectMany(static check => check.Diagnostics));
	}
	
	private static string OptedOut(string outputType) =>
		$"OutputType = \"{outputType}\"\nStandardLibrary = \"None\"\n";
	
	private async Task WriteProgramAsync(string source)
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "test.celp"), OptedOut("Executable"), Token);
		await File.WriteAllTextAsync(SourcePath, source, Token);
	}
	
	private async Task WriteLibraryProjectsAsync()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(LibraryPath)!);
		Directory.CreateDirectory(Path.GetDirectoryName(ProgramPath)!);
		await File.WriteAllTextAsync(Path.Combine(_directory, "lib", "lib.celp"), OptedOut("StaticLibrary"), Token);
		await File.WriteAllTextAsync(Path.Combine(_directory, "app", "test.celp"),
			OptedOut("Executable") + "\n[[ProjectReferences]]\nPath = '../lib/lib.celp'\n", Token);
		
		await File.WriteAllTextAsync(LibraryPath, LibrarySource, Token);
		await File.WriteAllTextAsync(ProgramPath, ProgramSource, Token);
	}
	
	private static ProjectCheck FindProject(BuildResult result, string directoryName) =>
		Assert.Single(result.Projects,
			project => Path.GetFileName(Path.GetDirectoryName(project.ProjectPath)) == directoryName);
	
	private static int CountPoolEntries(Builder builder) =>
		builder.TypePool!.CreateSnapshot().Collections.Sum(static collection =>
			((IEnumerable)collection).Cast<object>().Count());
	
	private static string Describe(BuildResult result) =>
		string.Join("\n", result.Projects.SelectMany(static project => project.Diagnostics));
	
	[Fact]
	public async Task ChecksWithoutBuilding()
	{
		await WriteProgramAsync(ValidSource);
		var output = new RecordingOutput();
		var result = await CheckAsync(CreateBuilder(output));
		
		Assert.True(result.Succeeded);
		Assert.False(Directory.Exists(Path.Combine(_directory, "bin")));
		var project = Assert.Single(result.Projects);
		Assert.Equal("test.celp", Path.GetFileName(project.ProjectPath));
		Assert.Empty(project.Diagnostics);
		Assert.NotEmpty(project.Files);
		Assert.Empty(output.Lines);
	}
	
	[Fact]
	public async Task SkipsDirectoryLinks()
	{
		await WriteProgramAsync(ValidSource);
		var links = Directory.CreateDirectory(Path.Combine(_directory, "out")).FullName;
		var outside = TestDirectory.Create("builder");
		await File.WriteAllTextAsync(Path.Combine(outside, "linked.ce"), InvalidSource, Token);
		List<string> junctions = [];
		
		try
		{
			await CreateDirectoryLinkAsync(Path.Combine(links, "broken"), Path.Combine(links, "gone"), junctions);
			await CreateDirectoryLinkAsync(Path.Combine(links, "cycle"), links, junctions);
			await CreateDirectoryLinkAsync(Path.Combine(links, "outside"), outside, junctions);
			
			var result = await CheckAsync(CreateBuilder(new RecordingOutput()));
			
			Assert.True(result.Succeeded, Describe(result));
			Assert.Single(Assert.Single(result.Projects).Files);
		}
		finally
		{
			foreach (var junction in junctions)
				Directory.Delete(junction);
			
			Directory.Delete(outside, true);
		}
	}
	
	private static async Task CreateDirectoryLinkAsync(string path, string target, List<string> junctions)
	{
		if (!OperatingSystem.IsWindows())
		{
			Directory.CreateSymbolicLink(path, target);
			return;
		}
		
		using var process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", path, target])
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true
		})!;
		
		await process.WaitForExitAsync(Token);
		Assert.Equal(0, process.ExitCode);
		junctions.Add(path);
	}
	
	[Fact]
	public async Task InlinesAcrossModulesAndStaticLibrariesInRelease()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(LibraryPath)!);
		Directory.CreateDirectory(Path.GetDirectoryName(ProgramPath)!);
		await File.WriteAllTextAsync(Path.Combine(_directory, "lib", "lib.celp"), OptedOut("StaticLibrary"), Token);
		await File.WriteAllTextAsync(LibraryPath,
			"mod lib\n\nscaled: pub fun(value: i32, factor: i32) -> i32 => value * factor\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "app", "test.celp"),
			OptedOut("Executable") + "\n[[ProjectReferences]]\nPath = '../lib/lib.celp'\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "app", "geometry.ce"), """
			mod geometry
			
			Vector: rec
			{
				x: i32
				y: i32
			
				+: op(a: Vector, b: Vector) -> Vector => Vector(a.x + b.x, a.y + b.y)
			}
			
			""", Token);
		
		await File.WriteAllTextAsync(ProgramPath, """
		                                          mod test
		                                          
		                                          use geometry
		                                          use lib
		                                          
		                                          main: fun -> i32
		                                          {
		                                          	val sum = geometry.Vector(1, 2) + geometry.Vector(3, 4)
		                                          	ret lib.scaled(sum.x, sum.y)
		                                          }
		                                          
		                                          """, Token);
		
		var output = new RecordingOutput();
		var builder = new Builder(new BuildOptions
		{
			Target = TargetTriple.FromHost().WithDefaultAbi(),
			OptimizeMode = OptimizeMode.Release,
			EmitsIr = true
		}, output);
		
		var result = await CompilerThread.Run(() =>
			builder.BuildAsync(Path.Combine(_directory, "app", "test.celp"), null, Token));
		
		Assert.True(result.Succeeded,
			string.Join('\n', output.Lines.Concat(output.Diagnostics.Select(static d => d.Message))));
		
		var ir = await File.ReadAllTextAsync(
			Assert.Single(Directory.GetFiles(Path.Combine(_directory, "app"), "*.ll", SearchOption.AllDirectories)),
			Token);
		
		Assert.DoesNotContain("call ", ir);
		Assert.Contains("ret i32 24", ir);
	}
	
	[Fact]
	public async Task InlinesLambdasPassedToGenericFunctionsInRelease()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(ProgramPath)!);
		await File.WriteAllTextAsync(Path.Combine(_directory, "app", "test.celp"), OptedOut("Executable"), Token);
		await File.WriteAllTextAsync(ProgramPath, """
		                                          mod test
		                                          
		                                          Shows[Q]: trait
		                                          {
		                                          	show[F: fun[imm[Q] -> bool]]: fun(self, check: F) -> bool
		                                          }
		                                          
		                                          [T]: impl Shows[T]
		                                          {
		                                          	show[F: fun[imm[T] -> bool]]: fun(self, check: F) -> bool => check(@self)
		                                          }
		                                          
		                                          Holder[T]: rec
		                                          {
		                                          	value: T
		                                          }
		                                          
		                                          Holder[T: Shows[Q]]: impl Shows[Q]
		                                          {
		                                          	show[F: fun[imm[Q] -> bool]]: fun(self, check: F) -> bool => self.value.show(check)
		                                          }
		                                          
		                                          count[T: Shows[i32]]: fun(first: T, second: T, limit: i32) -> i32
		                                          {
		                                          	var found = 0
		                                          	if first.show(fun(value: imm[i32]) -> bool => *value > limit)
		                                          		found += 1
		                                          
		                                          	if second.show(fun(value: imm[i32]) -> bool => *value > limit)
		                                          		found += 1
		                                          
		                                          	ret found
		                                          }
		                                          
		                                          apply[F: fun[i32 -> i32]]: fun(f: F, value: i32) -> i32 => f(value)
		                                          
		                                          negate: fun(value: i32) -> i32 => -value
		                                          
		                                          main: fun -> i32 => count(Holder(1), Holder(5), 0) * 10 + count(Holder(Holder(3)), Holder(Holder(4)), 3) +
		                                          	apply(negate, 0)
		                                          
		                                          """, Token);
		
		var output = new RecordingOutput();
		var builder = new Builder(new BuildOptions
		{
			Target = TargetTriple.FromHost().WithDefaultAbi(),
			OptimizeMode = OptimizeMode.Release,
			EmitsIr = true
		}, output);
		
		var result = await CompilerThread.Run(() =>
			builder.BuildAsync(Path.Combine(_directory, "app", "test.celp"), null, Token));
		
		Assert.True(result.Succeeded,
			string.Join('\n', output.Lines.Concat(output.Diagnostics.Select(static d => d.Message))));
		
		var ir = await File.ReadAllTextAsync(
			Assert.Single(Directory.GetFiles(Path.Combine(_directory, "app"), "*.ll", SearchOption.AllDirectories)),
			Token);
		
		Assert.DoesNotContain("call ", ir);
		Assert.Contains("ret i32 21", ir);
	}
	
	[Fact]
	public async Task CopiesContentAndRuntimeLibrariesNextToPrograms()
	{
		const string settings = "StandardLibrary = \"None\"\nSystemLinkPreference = \"Dynamic\"\n";
		var host = TargetTriple.FromHost().WithDefaultAbi();
		var provider = Path.Combine(_directory, "provider");
		var native = Path.Combine(_directory, "native");
		var app = Path.Combine(_directory, "app");
		Directory.CreateDirectory(provider);
		Directory.CreateDirectory(native);
		await File.WriteAllTextAsync(Path.Combine(provider, "provider.celp"),
			$"OutputType = \"StaticLibrary\"\n{settings}", Token);
		
		await File.WriteAllTextAsync(Path.Combine(provider, "provider.ce"),
			"mod provider\n\nadd: pub ext fun(a: i32, b: i32) -> i32 => a + b\n", Token);
		
		var built = await CompilerThread.Run(() =>
			new Builder(new BuildOptions { Target = host }, new RecordingOutput())
				.BuildAsync(Path.Combine(provider, "provider.celp"), null, Token));
		
		Assert.True(built.Succeeded);
		var libraryName = host.IsElf ? "libcounter.a" : "counter.lib";
		File.Copy(Path.Combine(provider, "bin", host.IsElf ? "libprovider.a" : "provider.lib"),
			Path.Combine(native, libraryName));
		
		Directory.Delete(provider, true);
		if (!host.IsElf)
			await File.WriteAllTextAsync(Path.Combine(native, "counter.dll"), "runtime", Token);
		
		await File.WriteAllTextAsync(Path.Combine(native, "native.celp"),
			$"OutputType = \"StaticLibrary\"\n{settings}Content = ['data.txt']\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(native, "native.ce"),
			"mod native\n\npub ext(\"counter\")\n{\n\tadd: fun(a: i32, b: i32) -> i32\n}\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(native, "data.txt"), "data", Token);
		string[] files =
		[
			"assets/a.png", "assets/sub/b.wav", "notes/x.txt", "notes/y.md", "deep/d.png", "deep/one/two/c.png",
			"deep/e.txt", "bin/stale.png"
		];
		
		foreach (var file in files)
		{
			var path = Path.Combine(app, file);
			Directory.CreateDirectory(Path.GetDirectoryName(path)!);
			await File.WriteAllTextAsync(path, file, Token);
		}
		
		await File.WriteAllTextAsync(Path.Combine(app, "test.celp"),
			$"OutputType = \"Executable\"\n{settings}Content = ['assets', 'notes/*.txt', '**/*.png']\n\n" +
			"[[ProjectReferences]]\nPath = '../native/native.celp'\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(app, "main.ce"),
			"mod test\n\nmain: fun -> i32 => native.add(1, 2) - 3\n",
			Token);
		
		var (result, output, _) = await BuildProgramAsync();
		Assert.True(result.Succeeded, output);
		
		var bin = Path.Combine(app, "bin");
		string[] copied =
		[
			"assets/a.png", "assets/sub/b.wav", "bin/stale.png", "data.txt", "deep/d.png", "deep/one/two/c.png",
			"notes/x.txt", ..host.IsElf ? Array.Empty<string>() : ["counter.dll"]
		];
		
		Assert.Equal(copied.Select(static file => file.Replace("bin/", "")).Order(StringComparer.Ordinal),
			Directory.EnumerateFiles(bin, "*", SearchOption.AllDirectories)
				.Select(file => Path.GetRelativePath(bin, file).Replace('\\', '/'))
				.Where(static file => file.Contains('/') || file.EndsWith(".txt") || file.EndsWith(".dll") ||
				                      file.EndsWith(".png"))
				.Order(StringComparer.Ordinal));
		
		Assert.Equal("deep/one/two/c.png", await File.ReadAllTextAsync(Path.Combine(bin, "deep", "one", "two", "c.png"),
			Token));
	}
	
	[Fact]
	public async Task ChecksPlainNamesOfContainedLibraries()
	{
		const string settings = "StandardLibrary = \"None\"\nSystemLinkPreference = \"Dynamic\"\n";
		Directory.CreateDirectory(Path.Combine(_directory, "d"));
		Directory.CreateDirectory(Path.Combine(_directory, "s"));
		await File.WriteAllTextAsync(Path.Combine(_directory, "test.celp"),
			$"OutputType = \"Executable\"\n{settings}\n[[ProjectReferences]]\nPath = 'd/d.celp'\n", Token);
		
		await File.WriteAllTextAsync(SourcePath, "mod test\n\nmain: fun -> i32 => d.call()\n", Token);
		await File.WriteAllTextAsync(Path.Combine(_directory, "d", "d.celp"),
			$"OutputType = \"SharedLibrary\"\n{settings}\n[[ProjectReferences]]\nPath = '../s/s.celp'\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "d", "d.ce"),
			"mod d\n\nrun: pub ext fun -> i32 => 2\n\ncall: pub fun -> i32 => s.run()\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "s", "s.celp"),
			$"OutputType = \"StaticLibrary\"\n{settings}", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "s", "s.ce"),
			"mod s\n\nrun: pub ext fun -> i32 => 1\n", Token);
		
		var result = await CheckAsync(CreateBuilder(new RecordingOutput()));
		
		Assert.False(result.Succeeded);
		var problem = Assert.Single(result.ProjectDiagnostics);
		Assert.Equal("'run' is defined by both 's' and 'd'", problem.Message);
		Assert.Equal(Path.Combine(_directory, "d", "d.celp"), problem.Projects[0], ignoreCase: true);
	}
	
	[Theory]
	[InlineData("0.5.0", null)]
	[InlineData("0.4.0", null)]
	[InlineData("0.4.0+dev", null)]
	[InlineData("0.3.9", "Pinned to Celvi 0.3.9, older than this compiler reads")]
	[InlineData("0.5.1", "Pinned to Celvi 0.5.1, newer than this compiler")]
	[InlineData("0.5.0+dev", "Pinned to Celvi 0.5.0+dev, newer than this compiler")]
	public async Task ChecksPinsAgainstTheVersionsTheCompilerReads(string pin, string? expected)
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "test.celp"),
			$"OutputType = \"Executable\"\nStandardLibrary = \"None\"\nCelviVersion = \"{pin}\"\n", Token);
		
		await File.WriteAllTextAsync(SourcePath, ValidSource, Token);
		var builder = new Builder(new BuildOptions
		{
			Target = TargetTriple.FromHost().WithDefaultAbi(),
			ChecksOnly = true
		}, new RecordingOutput())
		{
			CompilerVersion = SemanticVersion.Parse("0.5.0")!.Value,
			OldestRead = SemanticVersion.Parse("0.4.1")!.Value
		};
		
		var result = await CheckAsync(builder);
		string[] messages = expected is null ? [] : [expected];
		Assert.Equal(messages, result.ProjectDiagnostics.Select(static problem => problem.Message));
	}
	
	[Fact]
	public async Task ChecksWeakDefinitionsOfContainedLibraries()
	{
		const string settings = "StandardLibrary = \"None\"\nSystemLinkPreference = \"Dynamic\"\n";
		Directory.CreateDirectory(Path.Combine(_directory, "a"));
		Directory.CreateDirectory(Path.Combine(_directory, "b"));
		await File.WriteAllTextAsync(Path.Combine(_directory, "test.celp"),
			$"OutputType = \"Executable\"\n{settings}\n[[ProjectReferences]]\nPath = 'a/a.celp'\n\n" +
			"[[ProjectReferences]]\nPath = 'b/b.celp'\n", Token);
		
		await File.WriteAllTextAsync(SourcePath, "mod test\n\nmain: fun -> i32 => a.call() + b.call()\n", Token);
		foreach (var name in new[] { "a", "b" })
		{
			await File.WriteAllTextAsync(Path.Combine(_directory, name, $"{name}.celp"),
				$"OutputType = \"StaticLibrary\"\n{settings}", Token);
			
			await File.WriteAllTextAsync(Path.Combine(_directory, name, $"{name}.ce"),
				$"mod {name}\n\ncall: pub fun -> i32 => hook()\n\n" +
				"hook: pvt weak ext(\"celviSharedHook\") fun -> i32 => 1\n", Token);
		}
		
		var result = await CheckAsync(CreateBuilder(new RecordingOutput()));
		
		Assert.False(result.Succeeded);
		var problem = Assert.Single(result.ProjectDiagnostics);
		Assert.Equal("'celviSharedHook' has weak definitions in both 'a' and 'b'", problem.Message);
	}
	
	[Theory]
	[InlineData("sum")]
	[InlineData("choice")]
	[InlineData("block")]
	public async Task ReportsDeepNestingOnce(string shape)
	{
		const int depth = 8000;
		var body = shape switch
		{
			"sum" => $"ret {string.Join(" + ", Enumerable.Repeat("x", depth))}\n",
			"choice" => string.Concat(Enumerable.Range(0, depth).Select(static i => $"if x == {i}\n\tret {i}\nelse ")) +
			            "ret 0\n",
			_ =>
				$"{string.Concat(Enumerable.Repeat("{\n", depth))}{string.Concat(Enumerable.Repeat("}\n", depth))}ret 0\n"
		};
		
		await WriteProgramAsync($"mod test\n\nmain: fun -> i32\n{{\nvar x = 0\n{body}}}\n");
		var builder = CreateBuilder(new RecordingOutput());
		
		var result = await CompilerThread.Run(() => builder.BuildAsync(_directory, null, Token), 4 * 1024 * 1024);
		
		var error = Assert.Single(Assert.Single(result.Projects).Diagnostics);
		Assert.Equal("Nesting is too deep", error.Message);
	}
	
	[Fact]
	public async Task ChecksTraitConstantsOfInstances()
	{
		await WriteProgramAsync("""
		                        mod test
		                        
		                        Integer: trait
		                        {
		                        	bits: const u32
		                        }
		                        
		                        Box[T]: rec
		                        {
		                        	value: T
		                        }
		                        
		                        Box[T]: impl Integer
		                        {
		                        	bits: const u32 = Box[T].bits + 1
		                        }
		                        
		                        show[T: Integer]: fun -> u32 => T.bits
		                        
		                        main: fun -> i32 => i32(show[Box[i32]]())
		                        
		                        """);
		
		var result = await CheckAsync(CreateBuilder(new RecordingOutput()));
		
		var error = Assert.Single(Assert.Single(result.Projects).Diagnostics);
		Assert.Equal("'bits' depends on its own value", error.Message);
		Assert.Equal(15, error.SourceLocation.GetLineColumn().Line);
	}
	
	[Fact]
	public async Task ReportsErrorsThroughOutput()
	{
		await WriteProgramAsync(InvalidSource);
		var output = new RecordingOutput();
		var result = await CheckAsync(CreateBuilder(output));
		
		Assert.False(result.Succeeded);
		var project = Assert.Single(result.Projects);
		var error = Assert.Single(project.Diagnostics);
		Assert.Equal(DiagnosticSeverity.Error, error.Severity);
		Assert.Equal(SourcePath, error.SourceLocation.Source.FilePath);
		Assert.Equal([error], output.Diagnostics);
	}
	
	[Fact]
	public async Task ReadsUnsavedFilesInsteadOfDisk()
	{
		await WriteProgramAsync(ValidSource);
		var result = await CheckAsync(CreateBuilder(new RecordingOutput()),
			new Dictionary<string, string> { [Path.GetFullPath(SourcePath)] = InvalidSource });
		
		Assert.False(result.Succeeded);
		Assert.Single(Assert.Single(result.Projects).Diagnostics);
		Assert.Equal(ValidSource, await File.ReadAllTextAsync(SourcePath, Token));
	}
	
	[Fact]
	public async Task ReusesUnchangedDependencies()
	{
		await WriteLibraryProjectsAsync();
		var builder = CreateBuilder(new RecordingOutput());
		var first = await CheckAsync(builder);
		Assert.True(first.Succeeded, Describe(first));
		var poolSize = CountPoolEntries(builder);
		
		for (var edit = 1; edit <= 3; edit++)
		{
			var next = await CheckAsync(builder, new Dictionary<string, string>
			{
				[Path.GetFullPath(ProgramPath)] = ProgramSource + new string('\n', edit)
			});
			
			Assert.Same(FindProject(first, "lib"), FindProject(next, "lib"));
			Assert.NotSame(FindProject(first, "app"), FindProject(next, "app"));
			Assert.True(next.Succeeded, Describe(next));
			Assert.Equal(poolSize, CountPoolEntries(builder));
		}
	}
	
	private Task<BuildResult> EditAsync(Builder builder, string path, string text, Action<FileModel>? resolved = null,
		CancellationToken? ct = null) => CompilerThread.Run(() => builder.BuildAsync(_directory,
		new Dictionary<string, string> { [Path.GetFullPath(path)] = text }, ct ?? Token,
		edited: new(Path.GetFullPath(path), resolved)));
	
	[Fact]
	public async Task RechecksOnlyProjectsAnEditAffects()
	{
		await WriteLibraryProjectsAsync();
		var other = Path.Combine(_directory, "other", "other.ce");
		Directory.CreateDirectory(Path.GetDirectoryName(other)!);
		await File.WriteAllTextAsync(Path.ChangeExtension(other, ".celp"), OptedOut("StaticLibrary"), Token);
		await File.WriteAllTextAsync(other, "mod other\n\nfive: pub fun -> i32 => 5\n", Token);
		
		var builder = CreateBuilder(new RecordingOutput());
		await CheckAsync(builder);
		var first = await EditAsync(builder, LibraryPath, LibrarySource + "\n");
		var next = await EditAsync(builder, LibraryPath, LibrarySource + "\n\n");
		Assert.Same(FindProject(first, "other"), FindProject(next, "other"));
		Assert.NotSame(FindProject(first, "lib"), FindProject(next, "lib"));
		Assert.NotSame(FindProject(first, "app"), FindProject(next, "app"));
		Assert.True(next.Succeeded, Describe(next));
	}
	
	[Fact]
	public async Task ReusesProjectsWhoseFilesOpenUnchanged()
	{
		await WriteLibraryProjectsAsync();
		await File.WriteAllTextAsync(LibraryPath, LibrarySource, new UTF8Encoding(true), Token);
		var builder = CreateBuilder(new RecordingOutput());
		var first = await CheckAsync(builder);
		var opened = await CheckAsync(builder, new Dictionary<string, string>
		{
			[Path.GetFullPath(LibraryPath)] = LibrarySource,
			[Path.GetFullPath(ProgramPath)] = ProgramSource
		});
		
		Assert.Equal(first.Projects, opened.Projects);
	}
	
	[Fact]
	public async Task ResolvesTheEditedFileBeforeTheRest()
	{
		await WriteProgramAsync("mod test\n\nmain: fun -> i32 => last()\n");
		var last = Path.Combine(_directory, "zeta.ce");
		const string source = "mod test\n\nlast: fun -> i32 => 0\n";
		await File.WriteAllTextAsync(last, source, Token);
		var builder = CreateBuilder(new RecordingOutput());
		var first = await EditAsync(builder, last, source);
		
		var stopping = CancellationTokenSource.CreateLinkedTokenSource(Token);
		FileModel? resolved = null;
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => EditAsync(builder, last, source + "\n", file =>
		{
			resolved = file;
			stopping.Cancel();
		}, stopping.Token));
		
		Assert.Equal(last, resolved!.Path, StringComparer.OrdinalIgnoreCase);
		Assert.Contains(resolved.Model.References, static reference => reference.Symbol.Name == "last");
		
		var next = await EditAsync(builder, last, source + "\n", file => resolved = file);
		Assert.True(next.Succeeded, Describe(next));
		var models = Assert.Single(next.Projects).Models;
		Assert.Contains(resolved, models);
		var previous = Assert.Single(first.Projects).Models;
		Assert.Same(FindSyntax(previous, SourcePath), FindSyntax(models, SourcePath));
		Assert.NotSame(FindSyntax(previous, last), FindSyntax(models, last));
		
		static object? FindSyntax(IEnumerable<FileModel> files, string path) =>
			files.Single(file => string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase)).Syntax;
	}
	
	[Fact]
	public async Task RechecksChangedDependencies()
	{
		await WriteLibraryProjectsAsync();
		var builder = CreateBuilder(new RecordingOutput());
		var first = await CheckAsync(builder);
		var changed = await CheckAsync(builder, new Dictionary<string, string>
		{
			[Path.GetFullPath(LibraryPath)] = LibrarySource.Replace("total[T: Shape]", "sum[T: Shape]")
		});
		
		Assert.NotSame(FindProject(first, "lib"), FindProject(changed, "lib"));
		Assert.False(changed.Succeeded);
		Assert.Contains(FindProject(changed, "app").Diagnostics,
			static diagnostic => diagnostic.Message.Contains("total"));
		
		var restored = await CheckAsync(builder);
		Assert.True(restored.Succeeded, Describe(restored));
	}
	
	[Fact]
	public void SnapshotsCoverEveryField()
	{
		var typePool = new TypePool(ConversionTable.CreateNative(), new OperatorRegistry(), new SizeTable());
		var missing = new List<string>();
		foreach (var (owner, field) in FindStateFields(typePool))
		{
			var name = $"{owner.GetType().Name}.{field.Name}";
			var value = field.GetValue(owner);
			if (field.IsInitOnly)
			{
				if (IsMutableCollection(value?.GetType() ?? field.FieldType) &&
				    !typePool.CreateSnapshot().Collections.Any(saved => ReferenceEquals(saved, value)))
					missing.Add(name);
				
				continue;
			}
			
			var snapshot = typePool.CreateSnapshot();
			field.SetValue(owner, ChangeValue(field.FieldType, value, name));
			snapshot.Restore();
			if (!Equals(value, field.GetValue(owner)))
				missing.Add(name);
			
			field.SetValue(owner, value);
		}
		
		Assert.Empty(missing);
	}
	
	private static IEnumerable<(object Owner, FieldInfo Field)> FindStateFields(object root)
	{
		var pending = new Queue<object>([root]);
		var seen = new HashSet<object>(ReferenceEqualityComparer.Instance) { root };
		while (pending.TryDequeue(out var owner))
		{
			foreach (var field in owner.GetType()
				         .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
			{
				yield return (owner, field);
				if (field.GetValue(owner) is { } value && IsStateOwner(value.GetType()) && seen.Add(value))
					pending.Enqueue(value);
			}
		}
	}
	
	private static bool IsStateOwner(Type type) => type.IsClass && type.Assembly == typeof(TypePool).Assembly &&
	                                               !typeof(Symbol).IsAssignableFrom(type) &&
	                                               !typeof(Delegate).IsAssignableFrom(type) &&
	                                               !IsMutableCollection(type);
	
	private static bool IsMutableCollection(Type type) =>
		typeof(IEnumerable).IsAssignableFrom(type) && type != typeof(string) &&
		type.Namespace is not ("System.Collections.Immutable" or "System.Collections.Frozen");
	
	private static object? ChangeValue(Type type, object? value, string name) => value switch
	{
		bool flag => !flag,
		int number => number + 1,
		not null when !type.IsValueType => null,
		null when typeof(Delegate).IsAssignableFrom(type) => CreateDelegate(type),
		null when type.IsClass && !type.IsAbstract => RuntimeHelpers.GetUninitializedObject(type),
		_ => throw new InvalidOperationException($"Can't change {name}")
	};
	
	private static Delegate CreateDelegate(Type type)
	{
		var invoke = type.GetMethod(nameof(Action.Invoke))!;
		var parameters = invoke.GetParameters().Select(static p => Expression.Parameter(p.ParameterType)).ToArray();
		return Expression.Lambda(type, Expression.Default(invoke.ReturnType), parameters).Compile();
	}
}