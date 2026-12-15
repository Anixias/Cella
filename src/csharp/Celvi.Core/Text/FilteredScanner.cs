using System.Collections;

namespace Celvi.Core.Text;

public class FilteredScanner : IEnumerable<Token>
{
	private readonly Scanner _scanner;
	private readonly List<Token> _documentation = [];
	
	public IReadOnlyList<Token> Documentation => _documentation;
	
	public FilteredScanner(ISource source)
	{
		_scanner = new(source);
	}
	
	public ScanResult ScanToken(int position)
	{
		var pos = position;
		var result = _scanner.ScanToken(pos);
		while (result.NextPosition > pos && result.Token.Type.IsFiltered)
		{
			if (result.Token.Type == TokenType.DocumentationComment)
				_documentation.Add(result.Token);
			
			pos = result.NextPosition;
			result = _scanner.ScanToken(pos);
		}
		
		return result;
	}
	
	private IEnumerable<Token> ScanAllTokens()
	{
		var position = 0;
		var codeEnd = 0;
		while (ScanToken(position) is var lexerResult)
		{
			var token = lexerResult.Token;
			if (token.Type == TokenType.EndOfFile)
			{
				yield return Token.EndOfFile(token.SourceLocation.Source, codeEnd);
				
				break;
			}
			
			yield return token;
			codeEnd = token.SourceLocation.Range.End;
			if (lexerResult.NextPosition <= position)
				break;
			
			position = lexerResult.NextPosition;
		}
	}
	
	public IEnumerator<Token> GetEnumerator() => ScanAllTokens().GetEnumerator();
	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}