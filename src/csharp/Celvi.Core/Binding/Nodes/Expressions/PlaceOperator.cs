using Celvi.Core.Text;

namespace Celvi.Core.Binding.Nodes;

public enum PlaceOperator
{
	Dereference,
	Indexer
}

public static class PlaceOperatorExtensions
{
	public static string GetName(this PlaceOperator op) => op == PlaceOperator.Dereference ? "*" : "[]";
	
	public static TokenType GetOperator(this PlaceOperator op) =>
		op == PlaceOperator.Dereference ? TokenType.OpStar : TokenType.OpOpenBracket;
}