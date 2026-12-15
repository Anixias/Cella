using System.Text.Json.Nodes;
using Celvi.LanguageServer;
using Xunit;

namespace Celvi.Tests;

public sealed partial class LanguageServerTests
{
	private const char Cursor = '‸';
	private bool isInitialized;
	
	private async Task<(string Text, JsonArray Actions)> CodeActionsAtAsync(string marked)
	{
		var offset = marked.IndexOf(Cursor);
		var text = marked.Remove(offset, 1);
		if (!isInitialized)
		{
			await InitializeAsync();
			isInitialized = true;
		}
		
		await SetTextAsync(text);
		var line = text[..offset].Count(static c => c == '\n');
		var character = offset - (text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1);
		var position = new JsonObject { ["line"] = line, ["character"] = character };
		var id = await RequestAsync("textDocument/codeAction", new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = SourceUri },
			["range"] = new JsonObject { ["start"] = position, ["end"] = position.DeepClone() },
			["context"] = new JsonObject { ["diagnostics"] = new JsonArray() }
		});
		
		return (text, (JsonArray)(await ReadResponseAsync(id))["result"]!);
	}
	
	private async Task<string> FixAsync(string marked, string title)
	{
		var (text, actions) = await CodeActionsAtAsync(marked);
		var action = actions.FirstOrDefault(action => (string)action!["title"]! == title);
		Assert.True(action is not null,
			$"No '{title}' among: {string.Join(", ", actions.Select(static action => (string)action!["title"]!))}");
		
		return Apply(text, (JsonArray)action["edit"]!["changes"]![SourceUri]!);
	}
	
	private async Task<Dictionary<string, string>> MoveAsync(string marked, string title)
	{
		var (text, actions) = await CodeActionsAtAsync(marked);
		var action = actions.FirstOrDefault(action => (string)action!["title"]! == title);
		Assert.True(action is not null,
			$"No '{title}' among: {string.Join(", ", actions.Select(static action => (string)action!["title"]!))}");
		
		var files = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var change in (JsonArray)action["edit"]!["documentChanges"]!)
		{
			var uri = (string?)change!["uri"] ?? (string)change["textDocument"]!["uri"]!;
			var path = Protocol.ToPath(uri);
			var name = Path.GetFileName(path);
			if ((string?)change["kind"] == "create")
			{
				files[name] = "";
				continue;
			}
			
			if (!files.TryGetValue(name, out var current))
				current = Protocol.PathComparer.Equals(path, SourcePath)
					? text
					: (await File.ReadAllTextAsync(path, Token)).ReplaceLineEndings("\n");
			
			files[name] = Apply(current, (JsonArray)change["edits"]!);
		}
		
		return files;
	}
	
	private async Task<IEnumerable<string>> ActionTitlesAsync(string marked) =>
		(await CodeActionsAtAsync(marked)).Actions.Select(static action => (string)action!["title"]!);
	
	private static string Apply(string text, JsonArray edits)
	{
		foreach (var edit in edits.Reverse())
		{
			var range = edit!["range"]!;
			var start = Protocol.ToOffset(text, (int)range["start"]!["line"]!, (int)range["start"]!["character"]!);
			var end = Protocol.ToOffset(text, (int)range["end"]!["line"]!, (int)range["end"]!["character"]!);
			text = text[..start] + (string)edit["newText"]! + text[end..];
		}
		
		return text;
	}
	
	[Fact]
	public async Task FixesMisspelledNames()
	{
		Assert.Equal("mod test\n\ncount: fun -> i32 => 3\n\nmain: fun -> i32 => count()\n",
			await FixAsync("mod test\n\ncount: fun -> i32 => 3\n\nmain: fun -> i32 => co‸utn()\n",
				"Change to 'count'"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ConvertsBetweenBodyForms()
	{
		const string expression = "mod test\n\ntwice: fun(x: i32) -> i32 => x * 2\n\nmain: fun -> i32 => twice(2)\n";
		const string block =
			"mod test\n\ntwice: fun(x: i32) -> i32\n{\n\tret x * 2\n}\n\nmain: fun -> i32 => twice(2)\n";
		
		Assert.Equal(block,
			await FixAsync(expression.Replace("twice: fun(x", "tw‸ice: fun(x"), "Convert to block body"));
		
		Assert.Equal(expression, await FixAsync(block.Replace("twice: fun(x", "tw‸ice: fun(x"),
			"Convert to expression body"));
		
		const string action = "mod test\n\nshow: fun(x: i32) => x + 1\n\nmain: fun -> i32 => 0\n";
		Assert.Equal("mod test\n\nshow: fun(x: i32)\n{\n\tx + 1\n}\n\nmain: fun -> i32 => 0\n",
			await FixAsync(action.Replace("show:", "sh‸ow:"), "Convert to block body"));
		
		Assert.DoesNotContain("Convert to expression body",
			await ActionTitlesAsync("mod test\n\nma‸in: fun -> i32\n{\n\tval x = 1\n\tret x\n}\n"));
		
		Assert.Equal(expression, await FixAsync(block.Replace("{\n\tret", "‸{\n\tret"), "Convert to expression body"));
		Assert.Equal(expression, await FixAsync(block.Replace("\tret x", "\tr‸et x"), "Convert to expression body"));
		Assert.Equal(expression, await FixAsync(block.Replace("2\n}", "2\n}‸"), "Convert to expression body"));
		Assert.DoesNotContain("Convert to expression body",
			await ActionTitlesAsync(block.Replace("ret x * 2", "ret x * ‸2")));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Theory]
	[InlineData("Sorted: trait req Ord + ‸Eq", "Sorted: trait req Ord", "Remove redundant 'Eq'")]
	[InlineData("texture: ‸req Texture", "texture: Texture", "Remove redundant 'req'")]
	[InlineData("within[T: ‸Eq + Ord]", "within[T: Ord]", "Remove redundant 'Eq'")]
	public async Task RemovesRedundantMarkers(string marked, string replacement, string title)
	{
		var source = (await File.ReadAllTextAsync(Path.Combine(GoldenTests.GetSourceDirectory(), "Cases", "run",
			"redundant_markers.ce"), Token)).ReplaceLineEndings("\n");
		
		var original = marked.Replace(Cursor.ToString(), "");
		Assert.Equal(source.Replace(original, replacement), await FixAsync(source.Replace(original, marked), title));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task RemovesRedundantImports()
	{
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\nImports = [\"test.util.helper\"]\n", Token);
		
		await File.WriteAllTextAsync(Path.Combine(_directory, "util.ce"),
			"mod test.util\n\nhelper: pub fun -> i32 => 1\n\nother: pub fun -> i32 => 2\n", Token);
		
		const string body = "\nmain: fun -> i32 => helper() + other()\n";
		Assert.Equal("mod test\n\nuse test.util.other\n" + body,
			await FixAsync("mod test\n\nuse test.util.[‸helper, other]\n" + body, "Remove redundant import"));
		
		Assert.Equal("mod test\n\nuse test.util.other\n" + body,
			await FixAsync("mod test\n\nuse test.util.‸helper\nuse test.util.other\n" + body,
				"Remove redundant import"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private async Task<IEnumerable<string>> FadedRangesAsync(string text)
	{
		await SetTextAsync(text);
		var published = await ReadDiagnosticsAsync(static diagnostics => diagnostics.Count > 0);
		return ((JsonArray)published["params"]!["diagnostics"]!)
			.Where(static diagnostic => diagnostic!["tags"] is JsonArray tags && tags.Any(static tag => (int)tag! == 1))
			.Select(static diagnostic =>
			{
				var range = diagnostic!["range"]!;
				return $"{(int)range["start"]!["line"]!}:{(int)range["start"]!["character"]!}-" +
				       $"{(int)range["end"]!["line"]!}:{(int)range["end"]!["character"]!}";
			})
			.Order(StringComparer.Ordinal)
			.ToList();
	}
	
	[Fact]
	public async Task MovesTypesToTheirOwnFiles()
	{
		await WriteMoveUtilAsync();
		await File.WriteAllTextAsync(Path.Combine(_directory, "measured.ce"),
			"mod test\n\nuse test.util.helper\n\ntwice: fun -> i32 => helper() * 2\n", Token);
		
		const string source =
			"mod test\n\nuse test.util.[helper, Meters]\n\n// A point.\nPoint: rec\n{\n\tx: Meters\n}\n\n" +
			"Measured: trait\n{\n\tmeasure: fun(self) -> Meters\n}\n\n" +
			"main: fun -> i32 => helper()\n";
		
		var moved = await MoveAsync(source.Replace("Point: rec", "Po‸int: rec"), "Move to 'point.ce'");
		Assert.Equal("mod test\n\nuse test.util.Meters\n\n// A point.\nPoint: rec\n{\n\tx: Meters\n}\n",
			moved["point.ce"]);
		
		Assert.Equal(source.Replace("// A point.\nPoint: rec\n{\n\tx: Meters\n}\n\n", ""), moved["main.ce"]);
		
		moved = await MoveAsync(source.Replace("Measured: trait", "Measured‸: trait"), "Move to 'measured.ce'");
		Assert.Equal("mod test\n\nuse test.util.[helper, Meters]\n\ntwice: fun -> i32 => helper() * 2\n\n" +
		             "Measured: trait\n{\n\tmeasure: fun(self) -> Meters\n}\n", moved["measured.ce"]);
		
		Assert.Equal(source.Replace("Measured: trait\n{\n\tmeasure: fun(self) -> Meters\n}\n\n", ""),
			moved["main.ce"]);
		
		const string single = "mod test\n\nuse test.util.[helper, Meters]\nuse test.util.other\n\n" +
		                      "Point: rec\n{\n\tx: Meters\n}\n\nmain: fun -> i32 => helper()\n";
		
		moved = await MoveAsync(single.Replace("Point: rec", "Po‸int: rec"), "Move to 'point.ce'");
		Assert.Equal("mod test\n\nuse test.util.helper\nuse test.util.other\n\nmain: fun -> i32 => helper()\n",
			moved["main.ce"]);
		
		Assert.DoesNotContain("Move to 'main.ce'",
			await ActionTitlesAsync("mod test\n\nMa‸in: rec\n{\n}\n\nmain: fun -> i32 => 0\n"));
		
		Assert.DoesNotContain("Move to 'secret.ce'", await ActionTitlesAsync(
			"mod test\n\nSec‸ret: pvt rec\n{\n\tvalue: i32\n}\n\nmain: fun -> i32 => Secret(1).value\n"));
		
		Assert.DoesNotContain("Move to 'holder.ce'", await ActionTitlesAsync(
			"mod test\n\nHid: pvt rec\n{\n}\n\nHol‸der: rec\n{\n\thid: Hid\n}\n\nmain: fun -> i32 => 0\n"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ResolvesMovesWhenPicked()
	{
		await WriteMoveUtilAsync();
		await InitializeAsync(new JsonObject
		{
			["textDocument"] = new JsonObject
			{
				["codeAction"] = new JsonObject
				{
					["resolveSupport"] = new JsonObject { ["properties"] = new JsonArray("edit") }
				}
			}
		});
		
		isInitialized = true;
		var (_, actions) = await CodeActionsAtAsync(
			"mod test\n\nuse test.util.Meters\n\nPo‸int: rec\n{\n\tx: Meters\n}\n\n" +
			"main: fun -> i32 => 0\n");
		
		var action = actions.Single(action => (string)action!["title"]! == "Move to 'point.ce'")!;
		Assert.Null(action["edit"]);
		
		var resolved =
			await ReadResponseAsync(await RequestAsync("codeAction/resolve", (JsonObject)action.DeepClone()));
		
		var changes = (JsonArray)resolved["result"]!["edit"]!["documentChanges"]!;
		var source = changes.Last(change => change!["textDocument"] is not null)!;
		Assert.Equal(2, ((JsonArray)source["edits"]!).Count);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private Task WriteMoveUtilAsync() => File.WriteAllTextAsync(Path.Combine(_directory, "util.ce"),
		"mod test.util\n\nhelper: pub fun -> i32 => 1\n\nother: pub fun -> i32 => 2\n\n" +
		"Meters: pub rec\n{\n\tvalue: i32\n}\n", Token);
	
	[Fact]
	public async Task FadesAndRemovesUnusedImports()
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "util.ce"),
			"mod test.util\n\nhelper: pub fun -> i32 => 1\n\nother: pub fun -> i32 => 2\n", Token);
		
		const string body = "\nmain: fun -> i32 => helper()\n";
		Assert.Equal("mod test\n\nuse test.util.helper\n" + body,
			await FixAsync("mod test\n\nuse test.util.[helper, ‸other]\n" + body, "Remove unused import"));
		
		Assert.Equal("mod test\n\nuse test.util.helper\n" + body,
			await FixAsync("mod test\n\nuse test.util.helper\nuse test.util.‸other\n" + body,
				"Remove unused import"));
		
		Assert.Equal(["2:23-2:28"], await FadedRangesAsync("mod test\n\nuse test.util.[helper, other]\n" + body));
		Assert.Equal(["2:0-2:15"], await FadedRangesAsync("mod test\n\nuse test.util.*\n\nmain: fun -> i32 => 0\n"));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ChangesUnchangedVarsToVal()
	{
		Assert.Equal("mod test\n\nmain: fun -> i32\n{\n\tval x = 3\n\tret x\n}\n",
			await FixAsync("mod test\n\nmain: fun -> i32\n{\n\tvar ‸x = 3\n\tret x\n}\n", "Change to 'val'"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private const string PointerCalls = "mod test\n\n" +
	                                    "Shape: trait\n{\n\tarea: fun(self) -> i32\n}\n\n" +
	                                    "Circle: rec impl Shape\n{\n\tr: i32\n\n\tarea: fun(self) -> i32 => self.r\n}\n\n" +
	                                    "bump: fun(n: ptr[i32])\n{\n}\n\n" +
	                                    "read: fun(n: imm[i32]) -> i32 => *n\n\n" +
	                                    "swap[T]: fun(a: ptr[T], b: ptr[T])\n{\n}\n\n" +
	                                    "keep[T]: fun(value: T, other: imm[T])\n{\n}\n\n" +
	                                    "size: fun(n: ptr[i32]) -> i32 => 4\n" +
	                                    "size: fun(n: ptr[u8]) -> i32 => 1\n\n" +
	                                    "small: fun(n: imm[u8]) -> i32 => 1\n\n" +
	                                    "shorts: fun(n: imm[array[u16, 2]]) -> i32 => 1\n\n" +
	                                    "draw: fun(shape: imm[dyn[Shape]])\n{\n}\n\n" +
	                                    "main: fun -> i32\n{\n" +
	                                    "\tvar n = 1\n\tval k = 2\n\tconst c = 3\n\tval circle = Circle(4)\n" +
	                                    "\tval items = [5, 6]\n\tCALL\n\tret 0\n}\n";
	
	[Theory]
	[InlineData("bump(‸n)", "bump(@n)")]
	[InlineData("read(‸k)", "read(@k)")]
	[InlineData("read(‸circle.r)", "read(@circle.r)")]
	[InlineData("read(‸items[1])", "read(@items[1])")]
	[InlineData("draw(‸circle)", "draw(@circle)")]
	[InlineData("small(‸n)", "small(@n)")]
	[InlineData("read(‸7)", "read(@7)")]
	[InlineData("shorts(‸items)", "shorts(@items)")]
	[InlineData("shorts(‸[7, 8])", "shorts(@[7, 8])")]
	[InlineData("read(‸c)", "read(@c)")]
	[InlineData("small(‸7)", "small(@7)")]
	[InlineData("read(‸size(@n))", "read(@size(@n))")]
	[InlineData("draw(‸Circle(5))", "draw(@Circle(5))")]
	[InlineData("keep(k, ‸7)", "keep(k, @7)")]
	[InlineData("‸swap(n, n)", "swap(@n, @n)")]
	[InlineData("swap(@n, ‸n)", "swap(@n, @n)")]
	[InlineData("keep(k, ‸k)", "keep(k, @k)")]
	[InlineData("‸size(n)", "size(@n)")]
	[InlineData("val p: imm[i32] = ‸k", "val p: imm[i32] = @k")]
	public async Task AddsMissingAddresses(string marked, string replacement)
	{
		Assert.Equal(PointerCalls.Replace("CALL", replacement),
			await FixAsync(PointerCalls.Replace("CALL", marked), "Add '@'"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Theory]
	[InlineData("bump(‸k)")]
	[InlineData("bump(‸7)")]
	[InlineData("bump(‸c)")]
	[InlineData("read(‸k + 1)")]
	[InlineData("read(‸items.length)")]
	[InlineData("read(‸circle)")]
	[InlineData("draw(‸n)")]
	[InlineData("small(‸circle.r)")]
	[InlineData("small(‸items)")]
	[InlineData("‸swap(k, n)")]
	[InlineData("‸size(k)")]
	[InlineData("‸size(circle)")]
	public async Task AddsNoAddressesThatDoNotFit(string marked)
	{
		Assert.DoesNotContain("Add '@'", await ActionTitlesAsync(PointerCalls.Replace("CALL", marked)));
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task RemovesUnreachableCode()
	{
		Assert.Equal("mod test\n\nmain: fun -> i32\n{\n\tret 1\n}\n",
			await FixAsync("mod test\n\nmain: fun -> i32\n{\n\tret 1\n\t‸ret 2\n}\n", "Remove unreachable code"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task AddsMissingCases()
	{
		const string shape = "mod test\n\nShape: enum\n{\n\tcircle(radius: f64)\n\tsquare\n\tdot\n}\n\n";
		Assert.Equal(
			shape + "count: fun(s: Shape) -> i32 => match s { square => 1, circle(_) => panic, dot => panic }\n",
			await FixAsync(shape + "count: fun(s: Shape) -> i32 => ‸match s { square => 1 }\n", "Add missing cases"));
		
		Assert.Equal(
			shape +
			"count: fun(s: Shape) -> i32 => match s\n{\n\tsquare => 1\n\tcircle(_) => panic\n\tdot => panic\n}\n",
			await FixAsync(shape + "count: fun(s: Shape) -> i32 => ‸match s\n{\n\tsquare => 1\n}\n",
				"Add missing cases"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ConvertsBetweenIfChainsAndMatches()
	{
		const string guards =
			"mod test\n\nencode: fun(code: u32, out: ptr[u32]) -> usize\n{\n\tif code <= 0x7F\n\t{\n\t\t*out = code\n\t\tret 1\n\t}\n\t\n\tif code <= 0x7FF\n\t\tret 2\n\t\n\t// three bytes\n\tif 0x800 <= code && code < 0x10000\n\t\tret 3\n\t\n\tpanic \"invalid\"\n}\n";
		
		const string guardMatch =
			"mod test\n\nencode: fun(code: u32, out: ptr[u32]) -> usize\n{\n\tmatch code\n\t{\n\t\t<= 0x7F =>\n\t\t{\n\t\t\t*out = code\n\t\t\tret 1\n\t\t}\n\t\t<= 0x7FF => ret 2\n\t\t// three bytes\n\t\t0x800..0x10000 => ret 3\n\t\telse => panic \"invalid\"\n\t}\n}\n";
		
		Assert.Equal(guardMatch, await FixAsync(guards.Replace("\tif code <= 0x7FF", "\ti‸f code <= 0x7FF"),
			"Convert to 'match'"));
		
		Assert.Equal(guards, await FixAsync(guardMatch.Replace("match code", "mat‸ch code"), "Convert to 'if'"));
		
		const string encode =
			"mod test\n\nencode: fun(codePoint: char, destination: ptr[array[u8, 4]]) -> usize\n{\n\tval code = u32(codePoint)\n\tif code <= 0x7F\n\t{\n\t\t(*destination)[0] = u8(codePoint)\n\t\tret 1\n\t}\n\t\n\tif code <= 0x7FF\n\t{\n\t\t(*destination)[0] = u8(0xC0 | (code >> 6))\n\t\t(*destination)[1] = u8(0x80 | (code & 0x3F))\n\t\tret 2\n\t}\n\t\n\tif code <= 0xFFFF\n\t{\n\t\t(*destination)[0] = u8(0xE0 | (code >> 12))\n\t\t(*destination)[1] = u8(0x80 | ((code >> 6) & 0x3F))\n\t\t(*destination)[2] = u8(0x80 | (code & 0x3F))\n\t\tret 3\n\t}\n\t\n\tpanic \"invalid Unicode code point\"\n}\n";
		
		const string encodeMatch =
			"mod test\n\nencode: fun(codePoint: char, destination: ptr[array[u8, 4]]) -> usize\n{\n\tval code = u32(codePoint)\n\tmatch code\n\t{\n\t\t<= 0x7F =>\n\t\t{\n\t\t\t(*destination)[0] = u8(codePoint)\n\t\t\tret 1\n\t\t}\n\t\t<= 0x7FF =>\n\t\t{\n\t\t\t(*destination)[0] = u8(0xC0 | (code >> 6))\n\t\t\t(*destination)[1] = u8(0x80 | (code & 0x3F))\n\t\t\tret 2\n\t\t}\n\t\t<= 0xFFFF =>\n\t\t{\n\t\t\t(*destination)[0] = u8(0xE0 | (code >> 12))\n\t\t\t(*destination)[1] = u8(0x80 | ((code >> 6) & 0x3F))\n\t\t\t(*destination)[2] = u8(0x80 | (code & 0x3F))\n\t\t\tret 3\n\t\t}\n\t\telse => panic \"invalid Unicode code point\"\n\t}\n}\n";
		
		Assert.Equal(encodeMatch, await FixAsync(encode.Replace("if code <= 0xFFFF", "‸if code <= 0xFFFF"),
			"Convert to 'match'"));
		
		Assert.Equal(encode, await FixAsync(encodeMatch.Replace("match code", "match‸ code"), "Convert to 'if'"));
		
		const string chain =
			"mod test\n\npick: fun(x: i32) -> i32\n{\n\tvar y = 0\n\tvar z = 0\n\tif x == 1\n\t\ty = 2\n\telse if x == 2 || x == 3\n\t{\n\t\ty = 3\n\t\tz = 1\n\t}\n\telse if x > 10 && z == 0\n\t\ty = 4\n\telse\n\t\ty = 0\n\tret y + z\n}\n";
		
		const string chainMatch =
			"mod test\n\npick: fun(x: i32) -> i32\n{\n\tvar y = 0\n\tvar z = 0\n\tmatch x\n\t{\n\t\t1 => y = 2\n\t\t2, 3 =>\n\t\t{\n\t\t\ty = 3\n\t\t\tz = 1\n\t\t}\n\t\t> 10 if z == 0 => y = 4\n\t\telse => y = 0\n\t}\n\tret y + z\n}\n";
		
		Assert.Equal(chainMatch, await FixAsync(chain.Replace("else if x == 2", "else i‸f x == 2"),
			"Convert to 'match'"));
		
		Assert.Equal(chain, await FixAsync(chainMatch.Replace("match x", "‸match x"), "Convert to 'if'"));
		
		Assert.DoesNotContain("Convert to 'match'",
			await ActionTitlesAsync(
				"mod test\n\npick: fun(a: i32, b: i32) -> i32\n{\n\t‸if a == 1\n\t\tret 1\n\t\n\tif b == 2\n\t\tret 2\n\t\n\tret 0\n}\n"));
		
		Assert.DoesNotContain("Convert to 'match'",
			await ActionTitlesAsync(
				"mod test\n\npick: fun(a: i32) -> i32\n{\n\tvar y = 0\n\t‸if a == 1\n\t\ty = 1\n\t\n\tif a == 2\n\t\tret 2\n\t\n\tret y\n}\n"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ConvertsReturningChainsToMatchExpressions()
	{
		const string ifs =
			"mod test\n\nlengthOf: fun(codePoint: char) -> usize\n{\n\tval code = u32(codePoint)\n\tif code <= 0x7F\n\t\tret 1\n\t\n\tif code <= 0x7FF\n\t\tret 2\n\t\n\tif code <= 0xFFFF\n\t\tret 3\n\t\n\tret 4\n}\n";
		
		const string returned =
			"mod test\n\nlengthOf: fun(codePoint: char) -> usize\n{\n\tret match u32(codePoint)\n\t{\n\t\t<= 0x7F => 1\n\t\t<= 0x7FF => 2\n\t\t<= 0xFFFF => 3\n\t\telse => 4\n\t}\n}\n";
		
		const string statement =
			"mod test\n\nlengthOf: fun(codePoint: char) -> usize\n{\n\tmatch u32(codePoint)\n\t{\n\t\t<= 0x7F => ret 1\n\t\t<= 0x7FF => ret 2\n\t\t<= 0xFFFF => ret 3\n\t\telse => ret 4\n\t}\n}\n";
		
		const string declared =
			"mod test\n\nlengthOf: fun(codePoint: char) -> usize\n{\n\tval value = u32(codePoint)\n\tif value <= 0x7F\n\t\tret 1\n\t\n\tif value <= 0x7FF\n\t\tret 2\n\t\n\tif value <= 0xFFFF\n\t\tret 3\n\t\n\tret 4\n}\n";
		
		Assert.Equal(returned, await FixAsync(ifs.Replace("if code <= 0x7FF", "‸if code <= 0x7FF"),
			"Convert to 'match'"));
		
		Assert.Equal(declared, await FixAsync(returned.Replace("ret match", "ret ma‸tch"), "Convert to 'if'"));
		Assert.Null((await CodeActionsAtAsync(returned.Replace("ret match", "ret ma‸tch"))).Actions
			.First(static action => (string)action!["title"]! == "Convert to 'if'")!["command"]);
		
		Assert.Equal(declared, await FixAsync(statement.Replace("match u32", "‸match u32"), "Convert to 'if'"));
		Assert.Equal(returned, await FixAsync(declared.Replace("if value <= 0x7F\n", "i‸f value <= 0x7F\n"),
			"Convert to 'match'"));
		
		const string kept =
			"mod test\n\nlengthOf: fun(codePoint: char) -> usize\n{\n\tval code = u32(codePoint)\n\tif code <= 0x7F\n\t\tret 1\n\t\n\tif code <= 0x7FF\n\t\tret 2\n\t\n\tret usize(code)\n}\n";
		
		const string keptMatch =
			"mod test\n\nlengthOf: fun(codePoint: char) -> usize\n{\n\tval code = u32(codePoint)\n\tret match code\n\t{\n\t\t<= 0x7F => 1\n\t\t<= 0x7FF => 2\n\t\telse => usize(code)\n\t}\n}\n";
		
		Assert.Equal(keptMatch, await FixAsync(kept.Replace("if code <= 0x7FF", "‸if code <= 0x7FF"),
			"Convert to 'match'"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task RenamesIntroducedValues()
	{
		await InitializeAsync(new JsonObject { ["experimental"] = new JsonObject { ["renameCommand"] = true } });
		isInitialized = true;
		
		var (_, actions) = await CodeActionsAtAsync("mod test\n\nlengthOf: fun(codePoint: char) -> usize\n{\n" +
		                                            "\tret \u2038match u32(codePoint)\n\t{\n\t\t<= 0x7F => 1\n" +
		                                            "\t\telse => 2\n\t}\n}\n");
		
		var command = actions.First(static action => (string)action!["title"]! == "Convert to 'if'")!["command"]!;
		Assert.Equal("celvi.rename", (string)command["command"]!);
		Assert.Equal(SourceUri, (string)command["arguments"]![0]!);
		Assert.Equal(4, (int)command["arguments"]![1]!["line"]!);
		Assert.Equal(10, (int)command["arguments"]![1]!["character"]!);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ImplementsMissingMembers()
	{
		const string start = "mod test\n\nShape: trait\n{\n\tarea: fun(self) -> f64\n" +
		                     "\tscaled: fun(self, factor: f64) -> Self\n}\n\nSquare: rec\n{\n\tside: f64\n}\n\n";
		
		Assert.Equal(start + "Square: impl Shape\n{\n\tarea: fun(self) -> f64 => panic\n\t\n" +
		             "\tscaled: fun(self, factor: f64) -> Square => panic\n}\n",
			await FixAsync(start + "Square: impl ‸Shape\n{\n}\n", "Implement missing members"));
		
		Assert.Equal(start + "Square: impl Shape\n{\n\tarea: fun(self) -> f64 => self.side * self.side\n\t\n" +
		             "\tscaled: fun(self, factor: f64) -> Square => panic\n}\n",
			await FixAsync(start + "Square: impl ‸Shape\n{\n\tarea: fun(self) -> f64 => self.side * self.side\n}\n",
				"Implement missing members"));
		
		Assert.Equal(start + "Square: impl Shape\n{\n\tarea: fun(self) -> f64 => panic\n\t\n" +
		             "\tscaled: fun(self, factor: f64) -> Square => panic\n}\n",
			await FixAsync(start + "Square: impl ‸Shape\n", "Implement missing members"));
		
		Assert.Equal(start + "Square: impl Shape\n{\n\tarea: fun(self) -> f64 => panic\n\t\n" +
		             "\tscaled: fun(self, factor: f64) -> Square => panic\n}\n",
			await FixAsync(start + "Square: impl ‸Shape\n{\n\t\n}\n", "Implement missing members"));
		
		Assert.Equal(start + "Square: impl Shape\n{\n\tarea: fun(self) -> f64 => self.side * self.side\n\t\n" +
		             "\tscaled: fun(self, factor: f64) -> Square => panic\n}\n",
			await FixAsync(
				start + "Square: impl ‸Shape\n{\n\tarea: fun(self) -> f64 => self.side * self.side\n\t\n\n}\n",
				"Implement missing members"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ImplementsConstantMembers()
	{
		const string scored = "mod test\n\nScore: trait req copy\n{\n\tscore: fun(self) -> i32\n" +
		                      "\tlevel: fun -> Self\n}\n\n";
		
		Assert.Equal(scored + "i32: impl const Score\n{\n\tscore: const fun(self) -> i32 => panic\n\t\n" +
		             "\tlevel: const fun -> i32 => panic\n}\n",
			await FixAsync(scored + "i32: impl const ‸Score\n{\n}\n", "Implement missing members"));
		
		const string sized = "mod test\n\nSized: trait\n{\n\twidth: get(self) -> u32\n}\n\n";
		Assert.Equal(sized + "i32: impl const Sized\n{\n\twidth: const get(self) -> u32 => panic\n}\n",
			await FixAsync(sized + "i32: impl const ‸Sized\n{\n}\n", "Implement missing members"));
		
		const string levels = "mod test\n\nLevels: trait\n{\n\tlevel: prop u32\n\t{\n\t\tconst get(self)\n" +
		                      "\t\tset(mut self, value)\n\t}\n}\n\n";
		
		Assert.Equal(levels + "i32: impl Levels\n{\n\tlevel: prop u32\n\t{\n\t\tconst get(self) => panic\n" +
		             "\t\tset(mut self, value) => panic\n\t}\n}\n",
			await FixAsync(levels + "i32: impl ‸Levels\n{\n}\n", "Implement missing members"));
		
		Assert.Equal(levels + "i32: impl const Levels\n{\n\tlevel: const prop u32\n\t{\n\t\tget(self) => panic\n" +
		             "\t\tset(mut self, value) => panic\n\t}\n}\n",
			await FixAsync(levels + "i32: impl const ‸Levels\n{\n}\n", "Implement missing members"));
	}
	
	[Fact]
	public async Task ImplementsMissingConstantsAndImpliedMembers()
	{
		const string bounded =
			"mod test\n\nBounded: trait req copy\n{\n\ttop: const Self\n\tclamp: fun(self) -> Self\n}\n\n";
		
		Assert.Equal(
			bounded + "i32: impl Bounded\n{\n\ttop: const i32 = panic\n\t\n\tclamp: fun(self) -> i32 => panic\n}\n",
			await FixAsync(bounded + "i32: impl ‸Bounded\n{\n}\n", "Implement missing members"));
		
		const string numeric = "mod test\n\nOrdered: trait req copy\n{\n" +
		                       "\torder: fun(left: Self, right: Self) -> i32\n}\n\n" +
		                       "Numeric: trait req Ordered\n{\n\tzero: const Self\n}\n\n";
		
		Assert.Equal(numeric + "i32: impl Numeric\n{\n\tzero: const i32 = 0\n\t\n" +
		             "\torder: fun(left: i32, right: i32) -> i32 => panic\n}\n",
			await FixAsync(numeric + "i32: impl ‸Numeric\n{\n\tzero: const i32 = 0\n}\n",
				"Implement missing members"));
		
		const string limits = "mod test\n\nLimits: trait req copy\n{\n\tlow: const Self\n\thigh: const Self\n" +
		                      "\tmiddle: const Self\n}\n\n";
		
		Assert.Equal(limits + "i32: impl Limits\n{\n\tlow: const i32 = 0\n\thigh: const i32 = panic\n" +
		             "\tmiddle: const i32 = panic\n}\n",
			await FixAsync(limits + "i32: impl ‸Limits\n{\n\tlow: const i32 = 0\n}\n", "Implement missing members"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ImplementsMembersOfRequiredTraitsTogether()
	{
		const string traits = "mod test\n\nSame: trait\n{\n\tsame: fun(self, other: Self) -> bool\n}\n\n" +
		                      "Ranked: trait req Same\n{\n\trank: fun(self) -> i32\n}\n\n" +
		                      "Square: rec\n{\n\tside: i32\n}\n\n";
		
		Assert.Equal(traits + "Square: impl Ranked\n{\n\trank: fun(self) -> i32 => panic\n\t\n" +
		             "\tsame: fun(self, other: Square) -> bool => panic\n}\n",
			await FixAsync(traits + "Square: impl ‸Ranked\n{\n}\n", "Implement missing members"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ImportsTypesOfImplementedMembers()
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "util.ce"),
			"mod test.util\n\nSizer: pub rec\n{\n\tunit: i32\n}\n\nHolder: pub trait\n{\n}\n\n" +
			"Measure: pub trait\n{\n\tmeasure: fun(self, sizer: Sizer) -> i32\n" +
			"\tfit[H: Holder]: fun(self, holder: ptr[H])\n}\n", Token);
		
		Assert.Equal("mod test\n\nuse test.util.[Holder, Measure, Sizer]\n\nSquare: rec\n{\n\tside: i32\n}\n\n" +
		             "Square: impl Measure\n{\n\tmeasure: fun(self, sizer: Sizer) -> i32 => panic\n\t\n" +
		             "\tfit[H: Holder]: fun(self, holder: ptr[H]) => panic\n}\n",
			await FixAsync("mod test\n\nuse test.util.Measure\n\nSquare: rec\n{\n\tside: i32\n}\n\n" +
			               "Square: impl ‸Measure\n{\n}\n", "Implement missing members"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task ImportsNamesThatAreNotFound()
	{
		await File.WriteAllTextAsync(Path.Combine(_directory, "util.ce"),
			"mod test.util\n\nhelper: pub fun -> i32 => 1\n\nShape: pub rec\n{\n\tside: i32\n}\n\n" +
			"Span[T]: pub rec\n{\n\tlength: usize\n}\n", Token);
		
		Assert.Equal("mod test\n\nuse test.util.helper\n\nmain: fun -> i32 => helper()\n",
			await FixAsync("mod test\n\nmain: fun -> i32 => he‸lper()\n", "Import 'test.util.helper'"));
		
		Assert.Equal(
			"mod test\n\nuse test.util.[helper, Shape]\n\nmain: fun -> i32 => helper()\n\nmake: fun -> Shape => Shape(1)\n",
			await FixAsync(
				"mod test\n\nuse test.util.helper\n\nmain: fun -> i32 => helper()\n\nmake: fun -> Sh‸ape => Shape(1)\n",
				"Import 'test.util.Shape'"));
		
		Assert.Equal("mod test\n\nuse test.util.Span\n\nencode: fun(destination: Span[u16]) -> usize => 0\n",
			await FixAsync("mod test\n\nencode: fun(destination: Sp‸an[u16]) -> usize => 0\n",
				"Import 'test.util.Span'"));
		
		Assert.Equal(
			"mod test\n\nuse test.util.Span\n\nReader: rec\n{\n\tx: i32\n\t\n\tdecode: fun(source: Span[u16])\n}\n",
			await FixAsync("mod test\n\nReader: rec\n{\n\tx: i32\n\t\n\tdecode: fun(source: Sp‸an[u16])\n}\n",
				"Import 'test.util.Span'"));
		
		Assert.Equal("mod test\n\nuse test.util.Span\n\ndecode: fun(source: Span[u16])\n",
			await FixAsync("mod test\n\ndecode: fun(source: Sp‸an[u16])\n", "Import 'test.util.Span'"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	private async Task<JsonObject> RequestAtCursorAsync(string method, string marked, JsonObject? extra = null)
	{
		var offset = marked.IndexOf(Cursor);
		var text = marked.Remove(offset, 1);
		if (!isInitialized)
		{
			await InitializeAsync();
			isInitialized = true;
		}
		
		await SetTextAsync(text);
		var parameters = new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = SourceUri },
			["position"] = new JsonObject
			{
				["line"] = text[..offset].Count(static c => c == '\n'),
				["character"] = offset - (text.LastIndexOf('\n', Math.Max(offset - 1, 0)) + 1)
			}
		};
		
		foreach (var (key, value) in extra ?? [])
			parameters[key] = value?.DeepClone();
		
		return await ReadResponseAsync(await RequestAsync(method, parameters));
	}
	
	[Fact]
	public async Task DescribesAndEditsLints()
	{
		await File.WriteAllTextAsync(ProjectPath,
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\n\n[Lints]\nNeverChanged = \"Off\"\n", Token);
		
		await InitializeAsync();
		var projectUri = UriOf(ProjectPath);
		var described = await ReadResponseAsync(await RequestAsync("celvi/projectSettings", new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = projectUri }
		}));
		
		var settings = (JsonObject)described["result"]!;
		Assert.Equal("Off", (string?)settings["lintLevels"]!["NeverChanged"]);
		Assert.Contains((JsonArray)settings["lints"]!, lint => (string?)lint!["name"] == "UnreachableCode" &&
		                                                       (string?)lint["default"] == "Warning");
		
		var edited = await ReadResponseAsync(await RequestAsync("celvi/editProject", new JsonObject
		{
			["textDocument"] = new JsonObject { ["uri"] = projectUri },
			["edits"] = new JsonArray(
				new JsonObject { ["lint"] = "NeverChanged", ["value"] = "Error" },
				new JsonObject { ["lint"] = "FloatPattern", ["condition"] = "release", ["value"] = "Off" })
		}));
		
		var edit = Assert.Single((JsonArray)edited["result"]!["edits"]!)!;
		var text = Apply(await File.ReadAllTextAsync(ProjectPath, Token), new JsonArray(edit.DeepClone()));
		Assert.Equal(
			"OutputType = \"Executable\"\nStandardLibrary = \"None\"\n\n[Lints]\nNeverChanged = \"Error\"\n\n" +
			"[When.release.Lints]\nFloatPattern = \"Off\"\n", text);
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task RenamesNamesThatBreakNamingRules()
	{
		Assert.Equal("mod test\n\nmakeValue: fun -> i32 => 1\n\nmain: fun -> i32 => makeValue()\n",
			await FixAsync("mod test\n\nmake_‸value: fun -> i32 => 1\n\nmain: fun -> i32 => make_value()\n",
				"Rename to 'makeValue'"));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Theory]
	[InlineData("ti‸tle: const str = \"a\"\nboth: const str = \"{title}\" + title\n", 3)]
	[InlineData("run: fun\n{\n\tou‸ter: loop\n\t\tloop\n\t\t\tbreak outer\n}\n", 2)]
	public async Task RenamesEveryUse(string declarations, int count)
	{
		var renamed = await RequestAtCursorAsync("textDocument/rename", $"mod test\n\n{declarations}",
			new JsonObject { ["newName"] = "other" });
		
		Assert.Equal(count, ((JsonArray)renamed["result"]!["changes"]![SourceUri]!).Count);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task RenamesCapturedNames()
	{
		const string source =
			"mod test\n\nmain: fun -> i32\n{\n\tval st‸ep = 2\n\tval next = fun(x: i32) -> i32 => x + step\n\tret next(step)\n}\n";
		
		var renamed =
			await RequestAtCursorAsync("textDocument/rename", source, new JsonObject { ["newName"] = "size" });
		
		Assert.Equal(source.Replace("‸", "").Replace("step", "size"),
			Apply(source.Replace("‸", ""), (JsonArray)renamed["result"]!["changes"]![SourceUri]!));
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task RenamesSymbolsEverywhere()
	{
		const string source =
			"mod test\n\ncount: fun(start: i32) -> i32 => start + 1\n\nmain: fun -> i32 => co‸unt(1) + count(2)\n";
		
		var prepared = (await RequestAtCursorAsync("textDocument/prepareRename", source))["result"]!;
		Assert.Equal("count", (string)prepared["placeholder"]!);
		
		var renamed =
			await RequestAtCursorAsync("textDocument/rename", source, new JsonObject { ["newName"] = "total" });
		
		var edits = (JsonArray)renamed["result"]!["changes"]![SourceUri]!;
		Assert.Equal(
			"mod test\n\ntotal: fun(start: i32) -> i32 => start + 1\n\nmain: fun -> i32 => total(1) + total(2)\n",
			Apply(source.Replace("‸", ""), edits));
		
		var invalid = await RequestAtCursorAsync("textDocument/rename", source, new JsonObject { ["newName"] = "ret" });
		Assert.Equal("'ret' is a keyword", (string)invalid["error"]!["message"]!);
		
		Assert.Null((await RequestAtCursorAsync("textDocument/prepareRename",
			"mod test\n\nmain: fun -> i3‸2 => 1 + 2\n"))["result"]);
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Theory]
	[InlineData("mod test\n\nBuffer: rec\n{\n\tsize: usize\n\n\tlength: get(self) -> usize => self.size\n\n" +
	            "\tcount: prop usize\n\t{\n\t\tget(self) => self.size\n\t\tset(mut self, value) => self.size = value\n\t}\n}\n\n" +
	            "main: fun -> i32\n{\n\tvar buffer = Buffer(3)\n\tbuffer.count = 4\n\tret i32(buffer.length + buffer.count)\n}\n",
		"6:1:6 property declaration accessor|8:1:5 property declaration accessor|18:8:5 property accessor|" +
		"19:16:6 property accessor|19:32:5 property accessor")]
	[InlineData("mod test\n\ncheck: fun(start: i32, finish: i32)\n{\n\tif start > finish\n}\n",
		"4:4:5 parameter|4:12:6 parameter")]
	[InlineData("mod test\n\ncheck: fun(start: i32, finish: i32)\n{\n\twhile start > finish\n\tval x =\n}\n",
		"4:7:5 parameter|4:15:6 parameter")]
	[InlineData("mod test\n\nView: rec\n{\n\tlength: usize\n\n\tslice: fun(self, start: usize,\n\n" +
	            "\tfirst: fun(self) -> usize => self.length\n}\n",
		"2:0:4 struct declaration|6:1:5 method declaration|6:18:5 parameter declaration|8:1:5 method declaration")]
	[InlineData("mod test\n\nView: rec\n{\n\tlength: usize\n\n\tslice: fun(self) -> View[\n\n" +
	            "\tfirst: fun(self) -> usize => self.length\n}\n",
		"6:1:5 method declaration|8:1:5 method declaration")]
	[InlineData("mod test\n\nslice:\n\nhelper: fun(start: i32) -> i32 => start\n", "4:0:6 function declaration")]
	[InlineData(
		"mod test\n\nsame: fun(left: str) -> bool\n{\n\tif (left.byteLength !=-)\n\t\tret false\n\tret true\n}\n",
		"4:5:4 parameter|4:10:10 property accessor")]
	[InlineData("mod test\n\nsame: fun(left: array[i32, 2]) -> bool\n{\n\tif left[]\n\t\tret false\n\tif left[] !\n" +
	            "\t\tret false\n\tret true\n}\n",
		"4:4:4 parameter|6:4:4 parameter")]
	[InlineData("mod test\n\nBuffer-: rec\n{\n\tid: i32\n}\n\nsize: fun(b: Buffer) -> i32 => b.id\n",
		"2:0:6 struct declaration|7:13:6 struct|7:33:2 property")]
	[InlineData("mod test\n\nBits: union\n{\n\traw: u32\n\tvalue: f32\n}\n\nminimum: const f32 = Bits\n",
		"8:21:4 struct")]
	[InlineData("mod test.\n\nhelper: fun(start: i32) -> i32 => start\n",
		"2:0:6 function declaration|2:12:5 parameter declaration")]
	[InlineData("mod test\n\nPoint: rec\n{\n\tx: i32\n\n\tsum: fun(self) -> i32 => self.\n\n" +
	            "\tdouble: fun(self) -> i32 => self.x * 2\n}\n",
		"8:1:6 method declaration|8:34:1 property")]
	[InlineData("mod test\n\nfirst: fun -> i32 => second().\n\nsecond: fun -> i32 => 1\n",
		"2:21:6 function|4:0:6 function declaration")]
	[InlineData("mod test\n\nmain: fun -> i32\n{\n\tvar count = 1\n\tval\n\tcount = 2\n\tret count\n}\n",
		"6:1:5 variable|7:5:5 variable")]
	[InlineData("mod test\n\nshow: fun(a: i32, b: i32) => a\n\nmain: fun -> i32\n{\n\tval a = 1\n" +
	            "\tshow(\"\n\tshow(a, a)\n\tret 0\n}\n",
		"8:1:4 function|8:6:1 variable readonly")]
	[InlineData("mod test\n\nColor: enum\n{\n\tred\n\tgreen\n}\n\npick: fun(c: Color) -> i32\n{\n\tmatch c\n" +
	            "\t{\n\t\tred\n\t\tgreen => ret 2\n\t}\n\tret 0\n}\n",
		"10:7:1 parameter|13:2:5 enumMember")]
	[InlineData("mod test\n\nShape: enum\n{\n\tdot\n\tcircle(radius: f64)\n}\n\n" +
	            "size: fun(s: Shape) -> f64 => match s\n{\n\tdot => 0.0\n\tcircle(val r) => r\n}\n",
		"5:8:6 property declaration|10:1:3 enumMember|11:1:6 enumMember")]
	[InlineData("mod test\n\nBuffer: rec\n{\n\tsize: usize\n}.\n\nhelper: fun(b: Buffer) -> usize => b.size\n",
		"2:0:6 struct declaration|7:37:4 property")]
	[InlineData("mod test\n\nmain: fun -> i32 +\n{\n\tval count = 1\n\tret count\n}\n",
		"4:5:5 variable declaration readonly|5:5:5 variable readonly")]
	[InlineData("mod test\n\nOrd: trait req copy\n{\n\tcompare\n\t<: op(left: Self, right: Self) -> bool\n" +
	            "\t[]: op(self, index: usize) -> imm[bool]\n}\n",
		"5:7:4 parameter declaration|6:14:5 parameter declaration")]
	[InlineData("mod test\n\nShape: enum\n{\n\tcircle\n}\n\nmatching: fun(shape: Shape)\n{\n\tmatch shape\n}\n",
		"9:7:5 parameter")]
	public async Task ClassifiesNamesInUnfinishedCode(string source, string expected)
	{
		var tokens = await ClassifyAsync(source);
		foreach (var token in expected.Split('|'))
			Assert.Contains(token, tokens);
		
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task LeavesUnknownTypesUnclassified()
	{
		var tokens = await ClassifyAsync("mod test\n\nmake: fun -> Cursor[i32] => 0\n");
		Assert.DoesNotContain(tokens, static token => token.StartsWith("2:13:", StringComparison.Ordinal));
		Assert.Equal(0, await ShutDownAsync());
	}
}