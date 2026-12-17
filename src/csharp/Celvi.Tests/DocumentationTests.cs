using Celvi.Compiler;
using Celvi.Compiler.Building;
using Celvi.Core.Binding;
using Celvi.Core.Symbols;
using Celvi.Diagnostics;
using Xunit;

namespace Celvi.Tests;

public sealed class DocumentationTests : IDisposable
{
	private sealed class SilentOutput : IBuildOutput
	{
		public void WriteLine(string text)
		{
		}
		
		public void WriteError(string text)
		{
		}
		
		public void Report(IEnumerable<Diagnostic> diagnostics)
		{
		}
	}
	
	private readonly string _directory = TestDirectory.Create("documentation");
	
	public void Dispose() => Directory.Delete(_directory, true);
	
	private static CancellationToken Token => TestContext.Current.CancellationToken;
	
	private Task<ProjectCheck> CheckAsync(string source) => CheckAsync("", ("main.ce", source));
	
	private async Task<ProjectCheck> CheckAsync(string settings, params (string Name, string Text)[] files)
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "test.celp"),
			$"OutputType = \"StaticLibrary\"\n{settings}", Token);
		
		foreach (var (name, text) in files)
			await File.WriteAllTextAsync(Path.Combine(_directory, name), text, Token);
		
		var builder = new Builder(new()
		{
			Target = TargetTriple.FromHost().WithDefaultAbi(),
			ChecksOnly = true
		}, new SilentOutput());
		
		var result = await CompilerThread.Run(() =>
			builder.BuildAsync(Path.Combine(_directory, "test.celp"), null, Token));
		
		return result.Projects.Single(project => Path.GetFileName(project.ProjectPath) == "test.celp");
	}
	
	private static Symbol[] FindAll(ProjectCheck project, string name) =>
		[..project.Files.SelectMany(file => file.Symbol.Symbols.GetValueOrDefault(name, []))];
	
	private static FunctionSymbol FindMethod(ProjectCheck project, string type, string name) =>
		((RecordSymbol)FindAll(project, type).Single()).GetFunctions(name).Single().Function;
	
	private static string[] Read(ProjectCheck project, Symbol symbol) =>
	[
		..project.Documentation!.Find(symbol)
			.Select(static text => $"{text.Name}: {string.Concat(text.Spans.Select(static span => span.Text))}")
	];
	
	private static Symbol[] FindLinks(ProjectCheck project, Symbol symbol) =>
	[
		..project.Documentation!.Find(symbol).SelectMany(static text => text.Spans)
			.SelectMany(static span => span.Targets.AsEnumerable())
	];
	
	[Fact]
	public async Task SplitsCommentsIntoTextAndLabels()
	{
		var project = await CheckAsync("""
		                               mod test
		                               
		                               /// Copies, at @@once.
		                               ///
		                               ///   Keeps `@[this]` and list[0].
		                               ///
		                               /// @from Where it is.
		                               ///
		                               ///     Indented.
		                               /// @ret Either:
		                               /// - one
		                               /// - two
		                               ///
		                               /// ```celvi
		                               /// @nothing @@here @[there]
		                               /// ```
		                               /// Afterwards.
		                               copy: pub fun(from: i32) -> i32 => from
		                               
		                               """);
		
		Assert.Empty(project.Diagnostics);
		Assert.Equal([
			": Copies, at @once.\n\n  Keeps `@[this]` and list[0].\n\n```celvi\n@nothing @@here @[there]\n```\nAfterwards.",
			"from: Where it is.\n\n    Indented.", "ret: Either:\n- one\n- two"
		], Read(project, FindAll(project, "copy").Single()));
	}
	
	[Fact]
	public async Task LinksToParameters()
	{
		var project = await CheckAsync("""
		                               mod test
		                               
		                               /// Holds a @[T], at most @[limit].
		                               Box[T, const limit: i32]: pub rec
		                               {
		                               	value: T
		                               
		                               	/// Takes a @[value] like @[Box.value], a @[T] and a @[U].
		                               	put[U]: fun(mut self, value: T, other: U) {}
		                               }
		                               
		                               Box[E: copy, const size: i32]: impl
		                               {
		                               	/// A @[E] and @[size], see @[put].
		                               	///
		                               	/// @self Not @[limit].
		                               	take: fun(self) {}
		                               }
		                               
		                               Shape: pub enum
		                               {
		                               	/// As wide as @[radius].
		                               	circle(radius: i32)
		                               }
		                               
		                               """);
		
		Assert.Equal("'limit' not found", Assert.Single(project.Diagnostics).Message);
		var box = (RecordSymbol)FindAll(project, "Box").Single();
		var put = box.GetFunctions("put").Single().Function;
		Assert.Equal([box.TypeParameters[0], box.TypeParameters[1]], FindLinks(project, box));
		Assert.Equal([
			put.Parameters.Single(static parameter => parameter.Name == "value"),
			box.Members.Single(static member => member.Name == "value"), box.TypeParameters[0],
			put.DeclaredTypeParameters[0]
		], FindLinks(project, put));
		
		var shape = (EnumSymbol)FindAll(project, "Shape").Single();
		Assert.Equal([shape.Cases[0].Fields[0]], FindLinks(project, shape.Cases[0]));
	}
	
	[Fact]
	public async Task ShowsKeywordsAsCode()
	{
		var project = await CheckAsync("""
		                               mod test
		                               
		                               /// Gives @[$false] for @[$own] values, see @[check] and @[$copy].
		                               check: pub fun -> bool => false
		                               
		                               """);
		
		Assert.Empty(project.Diagnostics);
		var check = FindAll(project, "check").Single();
		Assert.Equal("Gives `false` for `own` values, see `check` and `copy`.",
			Markdown.Summarize(project.Documentation!.Find(check)));
	}
	
	[Fact]
	public async Task FillsInWhatACommentLeavesOut()
	{
		var project = await CheckAsync("""
		                               mod test
		                               
		                               /// Finds it.
		                               ///
		                               /// @path Where to look.
		                               /// @deep Whether to look everywhere.
		                               /// @ret What was found.
		                               find: pub fun(path: str, deep: bool) -> i32 => 1
		                               
		                               /// @use [find(str, bool)]
		                               /// @path Where to start.
		                               /// @limit When to stop.
		                               find: pub fun(path: str, limit: i32) -> i32 => 2
		                               
		                               /// Looks once.
		                               ///
		                               /// @use [find(str, i32)]
		                               look: pub fun(path: str) {}
		                               
		                               """);
		
		Assert.Empty(project.Diagnostics);
		Assert.Equal([
			": Finds it.", "path: Where to start.", "limit: When to stop.", "ret: What was found."
		], Read(project, FindAll(project, "find")[1]));
		
		Assert.Equal([": Looks once.", "path: Where to start."], Read(project, FindAll(project, "look").Single()));
	}
	
	[Fact]
	public async Task CombinesTheCommentsOfTraits()
	{
		var project = await CheckAsync("""
		                               mod test
		                               
		                               Second: pub trait
		                               {
		                               	/// From the second.
		                               	///
		                               	/// @loud Second loudness.
		                               	describe: fun(self, loud: bool) -> i32
		                               }
		                               
		                               First: pub trait
		                               {
		                               	/// From the first.
		                               	///
		                               	/// @loud First loudness.
		                               	/// @ret A number.
		                               	describe: fun(self, loud: bool) -> i32
		                               	
		                               	/// How many.
		                               	count: get(self) -> i32
		                               }
		                               
		                               Both: pub rec impl Second + First
		                               {
		                               	describe: fun(self, loud: bool) -> i32 => 1
		                               	count: get(self) -> i32 => 2
		                               }
		                               
		                               Own: pub rec impl Second
		                               {
		                               	/// Its own.
		                               	describe: fun(self, loud: bool) -> i32 => 1
		                               }
		                               
		                               """);
		
		Assert.Empty(project.Diagnostics);
		Assert.Equal([
			": From the first.\n\nFrom the second.", "loud: First loudness.\n\nSecond loudness.", "ret: A number."
		], Read(project, FindMethod(project, "Both", "describe")));
		
		Assert.Equal([": How many."],
			Read(project, ((RecordSymbol)FindAll(project, "Both").Single()).GetProperty("count")!));
		
		Assert.Equal([": Its own."], Read(project, FindMethod(project, "Own", "describe")));
	}
	
	[Fact]
	public async Task JoinsTheDescriptionsOfAModuleInFileNameOrder()
	{
		Directory.CreateDirectory(Path.Combine(_directory, "a"));
		var project = await CheckAsync("", ("b.ce", "/// Second.\nmod test\n"),
			(Path.Combine("a", "doc.ce"), "/// Third.\nmod test\n"), ("a.ce", "/// First.\nmod test\n"),
			("main.ce", "mod test\n\n/// See @[test].\nvalue: pub const i32 = 1\n"));
		
		Assert.Equal(Enumerable.Repeat("'test' is documented more than once", 3),
			project.Diagnostics.Select(static diagnostic => diagnostic.Message));
		
		var link = project.Documentation!.Find(FindAll(project, "value").Single())[0].Spans[1];
		Assert.Equal([": First.\n\nSecond.\n\nThird."], Read(project, Assert.Single(link.Targets)));
	}
	
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ReportsMissingDocumentationWhenAsked(bool reports)
	{
		const string source = """
		                      mod test
		                      
		                      undescribed: pub fun {}
		                      hidden: fun {}
		                      
		                      /// Described.
		                      Point: pub rec
		                      {
		                      	x: i32
		                      	y: pvt i32
		                      	
		                      	/// Adds.
		                      	add: fun(self) -> i32 => self.x
		                      	new: op {}
		                      }
		                      
		                      """;
		
		var project = await CheckAsync(reports ? "[Lints]\nMissingDocumentation = \"Warning\"\n" : "",
			("main.ce", source));
		
		string[] expected =
		[
			"'undescribed' has no documentation", "'x' has no documentation", "'new' has no documentation"
		];
		
		Assert.Equal(reports ? expected : [], project.Diagnostics
			.Where(static diagnostic => diagnostic.Lint == Lints.MissingDocumentation)
			.Select(static diagnostic => diagnostic.Message));
	}
}