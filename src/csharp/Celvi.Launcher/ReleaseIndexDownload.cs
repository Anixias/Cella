using System.Text.Json;

namespace Celvi.Launcher;

internal static class ReleaseIndexDownload
{
	private const string DefaultUrl = "https://celvi-lang.org/index.json";
	
	public static string Url => Environment.GetEnvironmentVariable("CELVI_INDEX_URL") is { Length: > 0 } url
		? url
		: DefaultUrl;
	
	public static async Task<ReleaseIndex> LoadAsync()
	{
		string text;
		try
		{
			await using var stream = await Downloads.OpenAsync(Url);
			using var reader = new StreamReader(stream);
			text = await reader.ReadToEndAsync();
		}
		catch (Exception exception) when (exception is HttpRequestException or IOException or TaskCanceledException)
		{
			throw new LauncherException($"Couldn't read the list of releases from {Url}: {exception.Message}");
		}
		
		try
		{
			using var document = JsonDocument.Parse(text);
			return ReleaseIndex.Parse(document.RootElement);
		}
		catch (JsonException exception)
		{
			throw new LauncherException($"The list of releases at {Url} is invalid: {exception.Message}");
		}
	}
}