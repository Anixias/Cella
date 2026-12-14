using System.Collections.Immutable;
using System.Numerics;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedLiteralExpressionNode(TypeSymbol type, object? value, IExpressionNode syntax)
	: IResolvedExpressionNode
{
	public TypeSymbol Type { get; } = type;
	public object? Value { get; } = value;
	public IExpressionNode Syntax { get; } = syntax;
	public UntypedType? UntypedSource { get; init; }
	public LiteralFold? Fold { get; init; }
	public ImmutableArray<IResolvedExpressionNode> Parts { get; init; } = [];
	
	public BigInteger? IntegerValue => Value switch
	{
		sbyte integer => integer,
		short integer => integer,
		int integer => integer,
		long integer => integer,
		Int128 integer => integer,
		byte integer => integer,
		ushort integer => integer,
		uint integer => integer,
		ulong integer => integer,
		UInt128 integer => integer,
		BigInteger integer => integer,
		_ => null
	};
}

public sealed class LiteralFold(TokenType op, ImmutableArray<ResolvedLiteralExpressionNode> operands)
{
	public TokenType Op { get; } = op;
	public ImmutableArray<ResolvedLiteralExpressionNode> Operands { get; } = operands;
	public Dictionary<IntegerType, BigInteger?> Values { get; } = [];
}