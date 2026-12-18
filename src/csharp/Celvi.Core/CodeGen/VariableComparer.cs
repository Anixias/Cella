using Celvi.Core.Binding;

namespace Celvi.Core.CodeGen;

internal sealed class VariableComparer(TypePool typePool) : IEqualityComparer<VariableInfo>
{
	public bool Equals(VariableInfo x, VariableInfo y) => x.Symbol == y.Symbol &&
	                                                      (x.Type == y.Type || typePool.RemoveNarrowing(x.Type) ==
		                                                      typePool.RemoveNarrowing(y.Type));
	
	public int GetHashCode(VariableInfo info) => info.Symbol.GetHashCode();
}