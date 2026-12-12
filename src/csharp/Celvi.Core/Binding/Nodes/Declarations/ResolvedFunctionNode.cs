using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedFunctionNode(FunctionInfo functionInfo, IResolvedNode? body, IDeclarationNode syntax)
	: IResolvedDeclarationNode
{
	public FunctionInfo FunctionInfo { get; } = functionInfo;
	public IResolvedNode? Body { get; } = body;
	public IDeclarationNode Syntax { get; } = syntax;
	public bool IsInline { get; init; }
}