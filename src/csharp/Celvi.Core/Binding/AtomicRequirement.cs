using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Text;

namespace Celvi.Core.Binding;

public sealed record AtomicRequirement
(
	TypeParameterSymbol Parameter,
	BinaryOperation Operation,
	string Operator,
	SourceLocation Location
);