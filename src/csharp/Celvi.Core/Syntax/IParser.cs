namespace Celvi.Core.Syntax;

public interface IParser<out T>
{
	T? Parse();
}