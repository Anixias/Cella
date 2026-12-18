using Celvi.Core.Binding;
using Celvi.Core.Symbols;

namespace Celvi.Core.CodeGen;

internal sealed class VariableComparer
(
	TypePool typePool,
	Func<IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol>> substitution
) : IEqualityComparer<VariableInfo>
{
	public bool Equals(VariableInfo x, VariableInfo y) => x.Symbol == y.Symbol &&
	                                                      (x.Type == y.Type || Concrete(x.Type) == Concrete(y.Type));
	
	private TypeSymbol Concrete(TypeSymbol type) => typePool.Substitute(typePool.RemoveNarrowing(type), substitution());
	
	public int GetHashCode(VariableInfo info) => info.Symbol.GetHashCode();
}