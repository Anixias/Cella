using Celvi.Core.Binding;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Collections;
using Celvi.Core.Lowering;
using Celvi.Core.Symbols;
using LLVMSharp.Interop;

namespace Celvi.Core.CodeGen;

internal sealed class ModuleState
(
	LoweredModule lowered,
	LLVMModuleRef module,
	LLVMDIBuilderRef diBuilder,
	TypePool typePool,
	Func<IReadOnlyDictionary<TypeParameterSymbol, TypeSymbol>> substitution
)
{
	public LoweredModule Lowered { get; } = lowered;
	public LLVMModuleRef Module { get; } = module;
	public LLVMDIBuilderRef DiBuilder { get; } = diBuilder;
	public Dictionary<TypeSymbol, LLVMTypeRef> Types { get; } = [];
	public Dictionary<string, LLVMMetadataRef> DebugNamespaces { get; } = [];
	public Dictionary<FunctionInfo, LLVMFunctionInfo> Functions { get; } = [];
	public Dictionary<TypeSymbol, LLVMValueRef> DropGlue { get; } = [];
	
	public Dictionary<VariableInfo, LLVMValueRef> Variables { get; } =
		new(new VariableComparer(typePool, substitution));
	
	public Dictionary<GlobalSymbol, LLVMValueRef> Globals { get; } = [];
	public Dictionary<GlobalSymbol, LLVMValueRef> StaticAccessors { get; } = [];
	public List<(LLVMValueRef Global, TypeSymbol Type)> DroppedStatics { get; } = [];
	public Dictionary<byte[], LLVMValueRef> Strings { get; } = new(ByteArrayComparer.Instance);
	public Dictionary<Constant, LLVMValueRef> ConstantStorage { get; } = [];
	public OrderedSet<ExternalLibrary> ExternalLibraries { get; } = [];
	public OrderedSet<string> ExternalFunctions { get; } = [];
	public OrderedSet<string> ExternalGlobals { get; } = [];
	public LLVMFunctionInfo? EntryPoint { get; set; }
	public LLVMMetadataRef DebugFile { get; set; }
	public Dictionary<string, LLVMMetadataRef> DebugFiles { get; } = [];
	public Dictionary<TypeSymbol, LLVMMetadataRef> DebugTypes { get; } = [];
}