using Xunit;

namespace Celvi.Tests;

public sealed partial class LanguageServerTests
{
	[Fact]
	public async Task HoversTypeMetadata()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         Range: rec
		                                         {
		                                         	low: f32
		                                         	high: f32
		                                         }
		                                         
		                                         Player: rec
		                                         {
		                                         	#Range(0, 10)
		                                         	speed: f32
		                                         }
		                                         
		                                         main: fun
		                                         {
		                                         	val player = Player(1)
		                                         	for field in typeOf(Player).fields
		                                         	{
		                                         		if field is Range r
		                                         		{
		                                         			val low = r.low
		                                         		}
		                                         
		                                         		val name = field.name
		                                         	}
		                                         }
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Equal(Code("val field: typeOf[Player].field"), await HoverAsync(17, 6));
		Assert.Equal(Code("val field: typeOf[Player].field"), await HoverAsync(19, 6));
		Assert.Equal(Code("Range: rec"), await HoverAsync(19, 15));
		Assert.Equal(Code("val r: Range"), await HoverAsync(19, 21));
		Assert.Equal(Code("Range: rec"), await HoverAsync(10, 3));
		Assert.Equal(Code("fields: prop typeOf[Player].fields"), await HoverAsync(17, 31));
		Assert.Equal(Code("name: prop str"), await HoverAsync(24, 20));
		Assert.Equal(2, (int)(await DefinitionAsync(10, 3))!["range"]!["start"]!["line"]!);
		
		var lines = (await File.ReadAllTextAsync(SourcePath, Token)).Split('\n');
		lines[24] = "\t\tval name = field.";
		await SetTextAsync(string.Join('\n', lines));
		Assert.Equal(["isWritable", "name", "of", "type"],
			ItemsOf(await AskAsync("textDocument/completion", 24, 19)).Keys.Order());
		
		lines[24] = "\t\tval name = typeOf(Player).";
		await SetTextAsync(string.Join('\n', lines));
		Assert.Equal(["cases", "constants", "fields", "functions", "methods", "name", "properties", "typeArguments"],
			ItemsOf(await AskAsync("textDocument/completion", 24, 28)).Keys.Order());
		
		lines[24] = "\t\tval count = typeOf(Player).fields.";
		await SetTextAsync(string.Join('\n', lines));
		Assert.Equal(["length"], ItemsOf(await AskAsync("textDocument/completion", 24, 36)).Keys.Order());
		
		lines[24] = "\t\tval copies = field.type: c";
		await SetTextAsync(string.Join('\n', lines));
		Assert.Contains("copy", ItemsOf(await AskAsync("textDocument/completion", 24, 28)).Keys);
		
		lines[10] = "\t#Ra";
		await SetTextAsync(string.Join('\n', lines));
		Assert.Contains("Range", ItemsOf(await AskAsync("textDocument/completion", 10, 4)).Keys);
		Assert.Equal(0, await ShutDownAsync());
	}
	
	[Fact]
	public async Task HoversCaseAndTypeArgumentMetadata()
	{
		await File.WriteAllTextAsync(SourcePath, """
		                                         mod test
		                                         
		                                         Color: enum
		                                         {
		                                         	red
		                                         	green
		                                         }
		                                         
		                                         Box[T]: rec
		                                         {
		                                         	value: T
		                                         }
		                                         
		                                         main: fun
		                                         {
		                                         	for case in typeOf(Color).cases
		                                         	{
		                                         		val value = case.value
		                                         	}
		                                         
		                                         	for argument in typeOf(Box[i32]).typeArguments
		                                         	{
		                                         		val name = argument.name
		                                         	}
		                                         }
		                                         """, Token);
		
		await InitializeAsync();
		Assert.Equal(Code("val case: typeOf[Color].case"), await HoverAsync(15, 6));
		Assert.Equal(Code("val value: Color"), await HoverAsync(17, 7));
		Assert.Equal(Code("val argument: typeOf[Box[i32]].typeArgument"), await HoverAsync(20, 6));
		
		var lines = (await File.ReadAllTextAsync(SourcePath, Token)).Split('\n');
		lines[17] = "\t\tval value = case.";
		await SetTextAsync(string.Join('\n', lines));
		Assert.Equal(["fields", "hasDefault", "name", "value"],
			ItemsOf(await AskAsync("textDocument/completion", 17, 19)).Keys.Order());
		
		Assert.Equal(0, await ShutDownAsync());
	}
}