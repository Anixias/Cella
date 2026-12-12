using Celvi.Core.Syntax.Nodes;

namespace Celvi.Core.Binding.Nodes;

public sealed class ResolvedExternalFunctionNode(FunctionInfo functionInfo, IDeclarationNode syntax)
	: IResolvedDeclarationNode
{
	public FunctionInfo FunctionInfo { get; } = functionInfo;
	public IDeclarationNode Syntax { get; } = syntax;
}