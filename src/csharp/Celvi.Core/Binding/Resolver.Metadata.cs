using System.Collections.Immutable;
using System.Numerics;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private readonly Dictionary<TypeParameterSymbol, MetadataLoop> _fieldTypeLoops = [];
	private readonly Dictionary<MetadataLoop, TypeParameterSymbol> _narrowings = [];
	private readonly HashSet<MetadataLoop> _writableLoops = [];
	private readonly HashSet<MetadataLoop> _readOnlyMethodLoops = [];
	private readonly HashSet<MetadataLoop> _valueArgumentLoops = [];
	private readonly Dictionary<TypeParameterSymbol, MetadataLoop> _instantiationLoops = [];
	private readonly Dictionary<TypeParameterSymbol, TypeParameterSymbol> _instantiationNarrowings = [];
	
	public IResolvedExpressionNode Visit(ModOfExpressionNode node)
	{
		var symbol = CurrentResolutionContext.Resolve(node.Path[0]);
		if (node.Path.Length == 1 && symbol is TypeParameterSymbol { IsModule: true } parameter)
			return new ResolvedTypeOfExpressionNode(parameter, _typePool.GetModuleInfoType(parameter), node);
		
		foreach (var part in node.Path.Skip(1))
		{
			symbol = (symbol as ModulePathSymbol)?.Children.GetValueOrDefault(part.Text);
			if (symbol is not null)
				RecordName?.Invoke(part, symbol);
		}
		
		if (symbol is not ModulePathSymbol path)
			return Error(node, $"'{string.Join('.', node.Path.Select(static part => part.Text))}' is not a module",
				CurrentTargetType);
		
		var module = _typePool.GetModuleType(path, CurrentResolutionContext.Modules!);
		return new ResolvedTypeOfExpressionNode(module, _typePool.GetModuleInfoType(module), node);
	}
	
	public IResolvedExpressionNode Visit(TypeOfExpressionNode node)
	{
		var described = (CurrentResolutionContext with { UntestedArguments = default }).ResolveType(node.Target);
		if (described is TypeParameterSymbol parameter && _fieldTypeLoops.TryGetValue(parameter, out var loop) &&
		    loop.Kind is MetadataListKind.Types or MetadataListKind.TypeArguments)
			return new ResolvedTypeOfExpressionNode(loop.ItemType, _typePool.CreateLoopVariableType(loop), node);
		
		return IsInvalid(described)
			? new ResolvedInvalidExpressionNode(node, CurrentTargetType)
			: new ResolvedTypeOfExpressionNode(described, _typePool.GetTypeInfoType(described), node);
	}
	
	private IResolvedExpressionNode ResolveMetadataMember(AccessExpressionNode node, IResolvedExpressionNode target)
	{
		var name = node.Member.Text;
		if (_typePool.ResolveMember(target.Type, name) is not PropertySymbol
		    {
			    Getter: NativeAccessor { Intrinsic: var intrinsic }
		    } property)
			return Error(node, DescribeMissingMember(target.Type, name), CurrentTargetType, node.Member.SourceLocation);
		
		RecordName?.Invoke(node.Member, property);
		RecordLoopVariable(node.Target, target);
		
		if (target.Type is LoopItemType { Loop: var used } &&
		    IsInLambda(used, node.Target, node.Target.SourceLocation.GetText().ToString()))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		return (intrinsic, target.Type) switch
		{
			(NativeMemberIntrinsic.TypeName, TypeInfoType info) => DescribeTypeName(node, info.Described),
			(NativeMemberIntrinsic.ItemName, FixedItemType item) =>
				new ResolvedLiteralExpressionNode(NativeSymbols.UntypedString, item.Item.Name, node),
			(NativeMemberIntrinsic.FieldType, FixedItemType item) =>
				new ResolvedTypeOfExpressionNode(item.Item.Type!, _typePool.GetTypeInfoType(item.Item.Type!), node),
			(NativeMemberIntrinsic.FieldIsWritable, FixedItemType { Item.Field: { } field } item) =>
				new ResolvedLiteralExpressionNode(NativeSymbols.Bool,
					item.Loop.View.CanWrite(item.Loop.Described, field),
					node),
			(NativeMemberIntrinsic.TypeName, ModuleInfoType info) => DescribeTypeName(node, info.Described),
			(NativeMemberIntrinsic.ModuleFunctions or NativeMemberIntrinsic.ModuleConstants
				or NativeMemberIntrinsic.ModuleVariables or NativeMemberIntrinsic.ModuleTypes
				or NativeMemberIntrinsic.ModuleModules, ModuleInfoType info) =>
				new ResolvedTypeOfExpressionNode(info.Described, _typePool.GetTypeOfMember(property), node),
			(NativeMemberIntrinsic.VariableValue, LoopItemType info) => ResolveVariableValue(node, info.Loop),
			(NativeMemberIntrinsic.TypeFields or NativeMemberIntrinsic.TypeCases or NativeMemberIntrinsic.TypeArguments
				or NativeMemberIntrinsic.TypeFunctions or NativeMemberIntrinsic.TypeMethods
				or NativeMemberIntrinsic.TypeConstants or NativeMemberIntrinsic.TypeProperties, TypeInfoType info) =>
				new ResolvedTypeOfExpressionNode(info.Described, _typePool.GetTypeOfMember(property), node),
			(NativeMemberIntrinsic.ListLength, MetadataListType list) => CountItems(node, list),
			(NativeMemberIntrinsic.ItemName, LoopItemType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.ItemName, NativeSymbols.UntypedString, node)
				{
					Loop = info.Loop
				},
			(NativeMemberIntrinsic.FieldType, LoopItemType info) =>
				new ResolvedTypeOfExpressionNode(info.Loop.ItemType, _typePool.GetTypeOfMember(property), node),
			(NativeMemberIntrinsic.CaseValue, LoopItemType info) => ResolveCaseValue(node, info.Loop),
			(NativeMemberIntrinsic.CaseFields, LoopItemType info) =>
				new ResolvedTypeOfExpressionNode(info.Loop.Described, _typePool.GetPayloadListType(info.Loop), node),
			(NativeMemberIntrinsic.CaseHasDefault, LoopItemType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.CaseHasDefault, NativeSymbols.Bool, node)
				{
					Loop = info.Loop
				},
			(NativeMemberIntrinsic.FieldIsWritable, LoopItemType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.FieldIsWritable, NativeSymbols.Bool, node)
				{
					Loop = info.Loop
				},
			(NativeMemberIntrinsic.FunctionValue, LoopItemType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.FunctionValue,
					GetItemValueType(info.Loop), node)
				{
					Loop = info.Loop
				},
			(NativeMemberIntrinsic.MethodIsMut, LoopItemType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.MethodIsMut, NativeSymbols.Bool, node)
				{
					Loop = info.Loop
				},
			(NativeMemberIntrinsic.ArgumentIsValue or NativeMemberIntrinsic.ArgumentValue
				or NativeMemberIntrinsic.ArgumentType, TypeInfoType { Described: TypeParameterSymbol parameter }) when
				_fieldTypeLoops.TryGetValue(parameter, out var arguments) =>
				ResolveArgumentMember(node, intrinsic, arguments, property),
			(NativeMemberIntrinsic.ConstantValue, LoopItemType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.ConstantValue,
					GetItemValueType(info.Loop), node)
				{
					Loop = info.Loop
				},
			(NativeMemberIntrinsic.FunctionIsGeneric, LoopItemType info) =>
				new ResolvedMetadataExpressionNode(MetadataKind.FunctionIsGeneric, NativeSymbols.Bool, node)
				{
					Loop = info.Loop
				},
			(NativeMemberIntrinsic.FunctionTypeParameters, LoopItemType info) =>
				new ResolvedTypeOfExpressionNode(info.Loop.Described, _typePool.GetTypeParameterListType(info.Loop),
					node),
			(NativeMemberIntrinsic.FunctionParameters, LoopItemType info) =>
				new ResolvedTypeOfExpressionNode(info.Loop.Described, _typePool.GetParameterListType(info.Loop), node),
			(NativeMemberIntrinsic.MethodOf or NativeMemberIntrinsic.PropertyOf, LoopItemType) => Error(node,
				$"Cannot use '{node.SourceLocation.GetText().ToString()}' outside a call", CurrentTargetType),
			_ => Error(node, "Cannot use methods as values", CurrentTargetType, node.Member.SourceLocation)
		};
	}
	
	private ResolvedUnaryOpExpressionNode ResolveVariableValue(AccessExpressionNode node, MetadataLoop loop)
	{
		var type = GetItemValueType(loop);
		var address = new ResolvedMetadataExpressionNode(MetadataKind.VariableAddress,
			_typePool.GetPointerType(type, !_writableLoops.Contains(loop)), node)
		{
			Loop = loop
		};
		
		return new ResolvedUnaryOpExpressionNode(address, new NativeImpl(TokenType.OpStar, type), node);
	}
	
	private IResolvedExpressionNode ResolveArgumentMember(AccessExpressionNode node, NativeMemberIntrinsic intrinsic,
		MetadataLoop loop, PropertySymbol property)
	{
		if (intrinsic == NativeMemberIntrinsic.ArgumentIsValue)
			return new ResolvedMetadataExpressionNode(MetadataKind.ArgumentIsValue, NativeSymbols.Bool, node)
			{
				Loop = loop
			};
		
		if (!_valueArgumentLoops.Contains(loop))
			return Error(node, $"Cannot use '{node.SourceLocation.GetText().ToString()}' outside a test of 'isValue'",
				CurrentTargetType);
		
		return intrinsic == NativeMemberIntrinsic.ArgumentValue
			? new ResolvedMetadataExpressionNode(MetadataKind.ArgumentValue, NativeSymbols.UntypedInteger, node)
			{
				Loop = loop
			}
			: new ResolvedTypeOfExpressionNode(loop.ValueType, _typePool.GetTypeOfMember(property), node);
	}
	
	private IResolvedExpressionNode DescribeTypeName(IExpressionNode node, TypeSymbol described) =>
		TypePool.ContainsTypeParameters(described)
			? new ResolvedMetadataExpressionNode(MetadataKind.TypeName, NativeSymbols.UntypedString, node)
			{
				Described = described
			}
			: new ResolvedLiteralExpressionNode(NativeSymbols.UntypedString, described.Name, node);
	
	private IResolvedExpressionNode CountItems(IExpressionNode node, MetadataListType list)
	{
		if (list is { Kind: MetadataListKind.Fields, Described: RecordSymbol { IsUnion: true } })
			return Error(node, "Cannot list the fields of unions", CurrentTargetType);
		
		if (list.CaseLoop is { } caseLoop)
			return new ResolvedMetadataExpressionNode(MetadataKind.ListLength, NativeSymbols.UIntSize, node)
			{
				Loop = caseLoop,
				ListKind = MetadataListKind.Payload
			};
		
		if (list.FunctionLoop is { } functionLoop)
			return new ResolvedMetadataExpressionNode(MetadataKind.ListLength, NativeSymbols.UIntSize, node)
			{
				Loop = functionLoop,
				ListKind = list.Kind
			};
		
		var view = ViewFields(list.Described);
		return TypePool.ContainsTypeParameters(list.Described)
			? new ResolvedMetadataExpressionNode(MetadataKind.ListLength, NativeSymbols.UIntSize, node)
			{
				Described = list.Described,
				ListKind = list.Kind,
				View = view
			}
			: new ResolvedLiteralExpressionNode(NativeSymbols.UIntSize,
				new BigInteger(_typePool.CountItems(list.Described, list.Kind, view)), node);
	}
	
	private FieldView ViewFields(TypeSymbol described)
	{
		var context = CurrentResolutionContext;
		return new(context.Modules, context.File, context.ContainingType,
			described is TypeParameterSymbol { IsSelf: true });
	}
	
	private static string DescribeList(MetadataListKind kind) => kind switch
	{
		MetadataListKind.Fields or MetadataListKind.Payload => "fields",
		MetadataListKind.Cases => "cases",
		MetadataListKind.Functions => "functions",
		MetadataListKind.Methods => "methods",
		MetadataListKind.Constants => "constants",
		MetadataListKind.Properties => "properties",
		MetadataListKind.Parameters => "parameters",
		MetadataListKind.Variables => "variables",
		MetadataListKind.Types => "types",
		MetadataListKind.Modules => "modules",
		_ => "type arguments"
	};
	
	private ForHeader? ResolveFieldLoop(ForStatementNode node, IResolvedExpressionNode source)
	{
		if (source is not ResolvedTypeOfExpressionNode { Type: MetadataListType list })
			return null;
		
		if (node.BindingMode is { } mode)
			return RejectIteration(node, $"Cannot use '{mode.Text}' in loops over {DescribeList(list.Kind)}",
				mode.SourceLocation);
		
		if (list is { Kind: MetadataListKind.Fields, Described: RecordSymbol { IsUnion: true } })
			Diagnostics.Add(new(DiagnosticSeverity.Error, node.Source.SourceLocation,
				"Cannot list the fields of unions"));
		
		var loop = new MetadataLoop(list, node.Binding.Text)
		{
			Owner = CurrentResolutionContext.ContainingFunction?.Symbol,
			View = ViewFields(list.Described)
		};
		
		if (loop.Kind != MetadataListKind.Cases)
			_fieldTypeLoops[loop.ItemType] = loop;
		
		var variable = new LocalVariableSymbol(node.Binding, _typePool.CreateLoopVariableType(loop), false)
		{
			IsLoopBinding = true
		};
		
		var bindsType = loop.Kind is MetadataListKind.Types or MetadataListKind.TypeArguments;
		if (bindsType)
			RecordName?.Invoke(node.Binding, loop.ItemType);
		
		return new(bindsType ? null : variable, (body, label, index) =>
			new ResolvedMetadataLoopStatementNode(loop, variable, body, label, node) { Index = index })
		{
			Loop = loop,
			ScopedType = bindsType ? loop.ItemType : null
		};
	}
	
	private (MetadataLoop Loop, IExpressionNode? Argument)? MatchMetadataOf(IExpressionNode node,
		NativeMemberIntrinsic intrinsic)
	{
		if (node is not CallExpressionNode
		    {
			    Target: AccessExpressionNode { Target: VarExpressionNode variable } access
		    } of ||
		    CurrentScope.Resolve(variable.Identifier.Text) is not LocalVariableSymbol
		    {
			    Type: LoopItemType info
		    } local ||
		    _typePool.ResolveMember(info, access.Member.Text) is not PropertySymbol
		    {
			    Getter: NativeAccessor { Intrinsic: var found }
		    } || found != intrinsic)
			return null;
		
		MarkUsed(local);
		RecordName?.Invoke(variable.Identifier, local);
		if (IsInLambda(info.Loop, variable, local.Name))
			return (info.Loop, null);
		
		if (of.Arguments is [var argument])
			return (info.Loop, argument);
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, access.Member.SourceLocation,
			$"'{access.Member.Text}' takes one value"));
		
		return (info.Loop, null);
	}
	
	private IResolvedExpressionNode? ResolveMetadataReceiver(MetadataLoop loop, IExpressionNode argument,
		bool isWritable)
	{
		var described = loop.Described;
		var receiver = AsPlace(VisitNode(argument, null));
		if (IsInvalid(receiver))
			return null;
		
		if (receiver.Type is PointerType { BaseType: var pointee } && IsDescribedBy(pointee, described))
			receiver = new ResolvedUnaryOpExpressionNode(receiver, new NativeImpl(TokenType.OpStar, pointee), argument);
		
		if (!IsDescribedBy(receiver.Type, described))
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, argument.SourceLocation,
				$"Cannot convert type '{receiver.Type.Name}' to '{described.Name}'"));
			
			return null;
		}
		
		if (!isWritable)
			return TakeImplicitAddress(receiver);
		
		if (IsWritablePlace(receiver))
			return new ResolvedMutArgumentExpressionNode(MakeWritable(receiver),
				_typePool.GetPointerType(receiver.Type),
				argument);
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, argument.SourceLocation,
			$"Cannot change '{argument.SourceLocation.GetText().ToString()}'"));
		
		return null;
	}
	
	private MetadataInstantiation? ResolveInstantiationArguments(MetadataLoop loop, IndexerExpressionNode node)
	{
		var arguments = node.Arguments
			.Select(argument => CurrentResolutionContext.ResolveGenericArgumentExpression(argument, null))
			.ToImmutableArray();
		
		if (arguments.Any(IsInvalid))
			return null;
		
		if (loop.Instantiations.FirstOrDefault(found => found.Arguments.SequenceEqual(arguments)) is { } existing)
			return existing;
		
		var standIn = new TypeParameterSymbol(
			$"{loop.VariableName}.type[{string.Join(", ", arguments.Select(static argument => argument.Name))}]", [])
		{
			IsImplicit = true
		};
		
		var instantiation = new MetadataInstantiation(standIn, arguments);
		loop.Instantiations.Add(instantiation);
		_instantiationLoops[standIn] = loop;
		return instantiation;
	}
	
	private IResolvedExpressionNode? ResolveInstantiation(IndexerExpressionNode node)
	{
		if (node.Target is not AccessExpressionNode { Target: VarExpressionNode variable } access ||
		    CurrentScope.Resolve(variable.Identifier.Text) is not LocalVariableSymbol
		    {
			    Type: LoopItemType { Loop.Kind: MetadataListKind.Functions or MetadataListKind.Methods } info
		    } local ||
		    _typePool.ResolveMember(info, access.Member.Text) is not PropertySymbol
		    {
			    Getter: NativeAccessor { Intrinsic: var intrinsic }
		    } || intrinsic is not (NativeMemberIntrinsic.FieldType or NativeMemberIntrinsic.FunctionValue))
			return null;
		
		MarkUsed(local);
		RecordName?.Invoke(variable.Identifier, local);
		if (IsInLambda(info.Loop, variable, local.Name) ||
		    ResolveInstantiationArguments(info.Loop, node) is not { } instantiation)
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		var standIn = instantiation.StandIn;
		return intrinsic == NativeMemberIntrinsic.FieldType
			? new ResolvedTypeOfExpressionNode(standIn, _typePool.GetTypeInfoType(standIn), node)
			: new ResolvedMetadataExpressionNode(MetadataKind.FunctionValue,
				_instantiationNarrowings.GetValueOrDefault(standIn, standIn), node)
			{
				Loop = info.Loop,
				Described = standIn
			};
	}
	
	private IResolvedExpressionNode? TryVisitMethodCall(CallExpressionNode node)
	{
		var bound = node.Target is IndexerExpressionNode { Target: var inner } ? inner : node.Target;
		if (MatchMetadataOf(bound, NativeMemberIntrinsic.MethodOf) is not var (loop, argument))
			return null;
		
		var instantiation = node.Target is IndexerExpressionNode indexer
			? ResolveInstantiationArguments(loop, indexer)
			: null;
		
		if (argument is null || node.Target is IndexerExpressionNode && instantiation is null ||
		    ResolveMetadataReceiver(loop, argument, !_readOnlyMethodLoops.Contains(loop)) is not { } receiver)
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		var method = new ResolvedMetadataExpressionNode(MetadataKind.BoundMethod,
			instantiation is { StandIn: var standIn }
				? _instantiationNarrowings.GetValueOrDefault(standIn, standIn)
				: GetItemValueType(loop), node.Target)
		{
			Loop = loop,
			Described = instantiation?.StandIn,
			Subject = receiver
		};
		
		return VisitIndirectCall(node, method);
	}
	
	private IResolvedExpressionNode? TryVisitPropertyRead(CallExpressionNode node)
	{
		if (MatchMetadataOf(node, NativeMemberIntrinsic.PropertyOf) is not var (loop, argument))
			return null;
		
		if (argument is null || ResolveMetadataReceiver(loop, argument, false) is not { } receiver)
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		var getter = new ResolvedMetadataExpressionNode(MetadataKind.BoundMethod,
			_typePool.GetFunctionType(false, [], GetItemValueType(loop)), node)
		{
			Loop = loop,
			Subject = receiver
		};
		
		return VisitIndirectCall(new CallExpressionNode(node.Target, [], node.SourceLocation)
		{
			OpenParen = node.OpenParen
		}, getter);
	}
	
	private IResolvedExpressionNode? TryVisitPropertyStore(BinaryOpExpressionNode node)
	{
		if (node.Op.Type != TokenType.OpEqual ||
		    MatchMetadataOf(node.Left, NativeMemberIntrinsic.PropertyOf) is not var (loop, argument))
			return null;
		
		if (!_writableLoops.Contains(loop))
			return Error(node, $"Cannot change '{node.Left.SourceLocation.GetText().ToString()}'", CurrentTargetType,
				node.Left);
		
		if (argument is null || ResolveMetadataReceiver(loop, argument, true) is not { } receiver)
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		var setter = new ResolvedMetadataExpressionNode(MetadataKind.BoundSetter,
			_typePool.GetFunctionType(false, [GetItemValueType(loop)], NativeSymbols.Void),
			node.Left)
		{
			Loop = loop,
			Subject = receiver
		};
		
		return VisitIndirectCall(new CallExpressionNode(node.Left, [node.Right], node.SourceLocation)
		{
			OpenParen = node.Op
		}, setter);
	}
	
	private IResolvedExpressionNode? TryVisitFixedFieldOf(CallExpressionNode node)
	{
		if (node.Target is not AccessExpressionNode { Target: VarExpressionNode variable } access ||
		    CurrentResolutionContext.ResolveNear(variable.Identifier.Text) is not LocalVariableSymbol
		    {
			    Type: FixedItemType { Item.Field: not null } item
		    } local ||
		    _typePool.ResolveMember(item, access.Member.Text) is not PropertySymbol
		    {
			    Getter: NativeAccessor { Intrinsic: NativeMemberIntrinsic.FieldOf }
		    })
			return null;
		
		MarkUsed(local);
		RecordName?.Invoke(variable.Identifier, local);
		if (node.Arguments is not [var argument])
			return Error(node, $"'{access.Member.Text}' takes one value", CurrentTargetType,
				access.Member.SourceLocation);
		
		var described = item.Loop.Described;
		var receiver = AsPlace(VisitNode(argument, null));
		if (IsInvalid(receiver))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (receiver.Type is PointerType { BaseType: var pointee } && pointee == described)
			receiver = new ResolvedUnaryOpExpressionNode(receiver, new NativeImpl(TokenType.OpStar, pointee), argument);
		
		return receiver.Type == described
			? new ResolvedAccessExpressionNode(receiver, item.Item.Field!, item.Item.Type!, node)
			: Error(node, $"Cannot convert type '{receiver.Type.Name}' to '{described.Name}'", CurrentTargetType,
				argument);
	}
	
	private IResolvedExpressionNode? TryVisitFieldOf(CallExpressionNode node)
	{
		if (TryVisitFixedFieldOf(node) is { } fixedField)
			return fixedField;
		
		if (node.Target is not AccessExpressionNode { Target: VarExpressionNode variable } access ||
		    CurrentScope.Resolve(variable.Identifier.Text) is not LocalVariableSymbol
		    {
			    Type: LoopItemType info
		    } local ||
		    _typePool.ResolveMember(info, access.Member.Text) is not PropertySymbol
		    {
			    Getter: NativeAccessor { Intrinsic: NativeMemberIntrinsic.FieldOf }
		    })
			return null;
		
		MarkUsed(local);
		RecordName?.Invoke(variable.Identifier, local);
		if (IsInLambda(info.Loop, variable, local.Name))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (node.Arguments is not [var argument])
			return Error(node, $"'{access.Member.Text}' takes one value", CurrentTargetType,
				access.Member.SourceLocation);
		
		var described = info.Loop.Described;
		var receiver = AsPlace(VisitNode(argument, null));
		if (IsInvalid(receiver))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		if (receiver.Type is PointerType { BaseType: var pointee } && IsDescribedBy(pointee, described))
			receiver = new ResolvedUnaryOpExpressionNode(receiver, new NativeImpl(TokenType.OpStar, pointee), argument);
		
		if (!IsDescribedBy(receiver.Type, described))
			return Error(node, $"Cannot convert type '{receiver.Type.Name}' to '{described.Name}'", CurrentTargetType,
				argument);
		
		if (info.Loop.CaseLoop is { } caseLoop && !ReadsKnownCase(receiver, caseLoop))
			return Error(node,
				$"'{argument.SourceLocation.GetText().ToString()}' might not be '{caseLoop.VariableName}'",
				CurrentTargetType, argument);
		
		return new ResolvedAccessExpressionNode(receiver,
			_writableLoops.Contains(info.Loop) ? info.Loop.WritableMember : info.Loop.Member,
			GetItemValueType(info.Loop), node);
	}
	
	private TypeSymbol GetItemValueType(MetadataLoop loop) =>
		_narrowings.GetValueOrDefault(loop, loop.ItemType) is { Shapes: [var shape, ..] }
			? CurrentResolutionContext.Narrow(shape)
			: _narrowings.GetValueOrDefault(loop, loop.ItemType);
	
	private bool IsDescribedBy(TypeSymbol type, TypeSymbol described) =>
		type == described || type is TypeParameterSymbol parameter &&
		_fieldTypeLoops.TryGetValue(parameter, out var loop) && loop.ItemType == described;
	
	private IResolvedExpressionNode? TryResolveMetadataTest(IsExpressionNode node, IResolvedExpressionNode value)
	{
		RecordLoopVariable(node.Value, value);
		if (value.Type is FixedItemType fixedItem)
			return ResolveFixedAttributeTest(node, fixedItem);
		
		if (value.Type is LoopItemType info)
			return IsInLambda(info.Loop, node.Value, node.Value.SourceLocation.GetText().ToString())
				? new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool)
				: ResolveAttributeTest(node, info.Loop, null);
		
		if (value.Type is TypeInfoType typeInfo)
			return ResolveAttributeTest(node, null, typeInfo.Described);
		
		return value.Type is TypeParameterSymbol parameter && _fieldTypeLoops.TryGetValue(parameter, out var loop)
			? ResolveFieldTraitTest(node, value, loop)
			: null;
	}
	
	private IResolvedExpressionNode ResolveFixedAttributeTest(IsExpressionNode node, FixedItemType item)
	{
		if (GetTestedTypeNode(node) is not { } typeNode)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		if (node.Pattern.Binding is { } binding)
			return Error(node, "Cannot bind attributes in templates", NativeSymbols.Bool, binding.SourceLocation);
		
		var type = CurrentResolutionContext.ResolveType(typeNode);
		return IsInvalid(type)
			? new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool)
			: new ResolvedLiteralExpressionNode(NativeSymbols.Bool,
				_typePool.FindAttribute(item.Item, null, type) is not null, node);
	}
	
	private ITypeNode? GetTestedTypeNode(IsExpressionNode node)
	{
		var pattern = node.Pattern;
		if (pattern.Kind is not (PatternKind.Case or PatternKind.Type) || pattern.HasParentheses)
		{
			Diagnostics.Add(new(DiagnosticSeverity.Error, pattern.SourceLocation, "Expected a type"));
			return null;
		}
		
		return pattern.Type ?? (pattern.TypePath.IsEmpty
			? new IdentifierTypeNode(pattern.CaseName)
			: new QualifiedTypeNode(pattern.SourceLocation, [..pattern.TypePath, pattern.CaseName]));
	}
	
	private IResolvedExpressionNode ResolveAttributeTest(IsExpressionNode node, MetadataLoop? loop, TypeSymbol? owner)
	{
		RejectConstantPattern(node.Pattern);
		if (GetTestedTypeNode(node) is not { } typeNode)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var names = DeclareTestNames([typeNode], node.Pattern.Declared);
		return WithTestNames(names, () => ResolveAttributeTest(node, typeNode, names, loop, owner));
	}
	
	private IResolvedExpressionNode ResolveAttributeTest(IsExpressionNode node, ITypeNode typeNode, TestNames names,
		MetadataLoop? loop, TypeSymbol? owner)
	{
		var type = CurrentResolutionContext.ResolveType(typeNode);
		if (IsInvalid(type))
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		AssignDerivations(names, [(type, owner, DerivationSource.Attribute)], loop);
		var trailing = node.Pattern.Binding;
		if (trailing?.Mode is { } mode)
			Diagnostics.Add(new(DiagnosticSeverity.Error, mode.SourceLocation, mode.Type == TokenType.OpAt
				? "Cannot change attributes"
				: $"Cannot use '{mode.Text}' after a type"));
		
		var binding = trailing?.CaseName is { IsDiscard: false } token
			? new LocalVariableSymbol(token, _typePool.GetPointerType(type, true), false)
			{
				IsPatternBinding = true,
				IsAlias = true
			}
			: null;
		
		var subject = new ResolvedMetadataExpressionNode(MetadataKind.AttributeTest, NativeSymbols.Bool, node.Value)
		{
			Loop = loop,
			Described = owner,
			Tested = type
		};
		
		var pattern = new ResolvedPattern(null, [])
		{
			TestedType = type,
			TypeBinding = binding,
			AttributeLoop = loop,
			AttributeOwner = owner,
			DeclaredTypes = names.Named
		};
		
		return new ResolvedIsExpressionNode(subject, pattern, false, false, node);
	}
	
	private IResolvedExpressionNode ResolveFieldTraitTest(IsExpressionNode node, IResolvedExpressionNode value,
		MetadataLoop loop)
	{
		if (GetTestedTypeNode(node) is not { } typeNode)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		var names = DeclareTestNames([typeNode], node.Pattern.Declared);
		return WithTestNames(names, () => ResolveFieldTraitTest(node, typeNode, names, value, loop));
	}
	
	private IResolvedExpressionNode ResolveFieldTraitTest(IsExpressionNode node, ITypeNode typeNode, TestNames names,
		IResolvedExpressionNode value, MetadataLoop loop)
	{
		var narrowed = new TypeParameterSymbol(loop.ItemType.Name, []) { IsImplicit = true };
		if ((CurrentResolutionContext with { TraitSelf = narrowed }).ResolveTrait(typeNode) is not { } trait)
			return new ResolvedInvalidExpressionNode(node, NativeSymbols.Bool);
		
		AssignDerivations(names, [(trait, narrowed, DerivationSource.Conformance)], null);
		var current = _narrowings.GetValueOrDefault(loop, loop.ItemType);
		_typePool.SetBounds(narrowed, [.._typePool.GetBounds(current), trait]);
		_typePool.CopyConstantBounds(current, narrowed);
		var isConstant = node.Pattern.Constant is not null;
		if (isConstant)
			_typePool.AddConstantBound(narrowed, trait);
		
		_typePool.InheritSelfConstraints(narrowed);
		loop.Narrowed.Add(narrowed);
		_fieldTypeLoops[narrowed] = loop;
		
		var trailing = node.Pattern.Binding;
		var isMut = trailing?.Mode?.Type == TokenType.OpAt && IsWritableSource(value);
		if (trailing?.Mode is { Type: not TokenType.OpAt } mode)
			Diagnostics.Add(
				new(DiagnosticSeverity.Error, mode.SourceLocation, $"Cannot use '{mode.Text}' after a type"));
		
		var binding = trailing?.CaseName is { IsDiscard: false } token
			? trailing.Mode?.Type == TokenType.OpAt
				? new LocalVariableSymbol(token, _typePool.GetPointerType(narrowed, !isMut), false)
				{
					IsPatternBinding = true,
					IsPointerBinding = true
				}
				: new LocalVariableSymbol(token, _typePool.GetPointerType(narrowed, true), false)
				{
					IsPatternBinding = true,
					IsAlias = true
				}
			: null;
		
		var pattern = new ResolvedPattern(null, [])
		{
			TestedType = trait,
			TypeBinding = binding,
			TraitLoop = loop,
			NarrowedType = narrowed,
			IsConstantTest = isConstant,
			DeclaredTypes = names.Named
		};
		
		return new ResolvedIsExpressionNode(value, pattern, isMut, false, node);
	}
	
	private void RejectConstantPattern(PatternNode pattern)
	{
		if (pattern.Constant is { } constant)
			Diagnostics.Add(new(DiagnosticSeverity.Error, constant.SourceLocation,
				$"Cannot use '{constant.Text}' in this pattern"));
	}
	
	private TypeSymbol? ResolveTestedType(IExpressionNode expression)
	{
		if (expression is not (VarExpressionNode or AccessExpressionNode or IndexerExpressionNode
			    or TypeExpressionNode) ||
		    (CurrentResolutionContext with { UntestedArguments = default }).TryResolveExpressionAsType(expression) is
		    not { } type || ModuleType.Describes(type))
			return null;
		
		return type is TypeParameterSymbol parameter && _fieldTypeLoops.TryGetValue(parameter, out var loop) &&
		       loop.Kind is MetadataListKind.Types or MetadataListKind.TypeArguments
			? loop.ItemType
			: type;
	}
	
	private ResolvedInvalidExpressionNode RejectTypeOfTest(IExpressionNode node, IExpressionNode subject) =>
		Error(node, $"Cannot test '{subject.SourceLocation.GetText().ToString()}'", NativeSymbols.Bool, subject);
	
	private bool IsMetadataSubject(IResolvedExpressionNode value) =>
		TypePool.IsMetadataType(value.Type) ||
		value.Type is TypeParameterSymbol parameter && _fieldTypeLoops.ContainsKey(parameter);
	
	private (List<ResolvedPattern> Patterns, IResolvedExpressionNode? Guard) ResolveMetadataArm(IExpressionNode subject,
		ImmutableArray<PatternNode> patterns, IExpressionNode? guard)
	{
		if (patterns.IsEmpty)
			return ([], null);
		
		var tested = subject is TypeOfExpressionNode described ? new TypeExpressionNode(described.Target) : subject;
		var tests = patterns
			.Select(pattern =>
				VisitNode(new IsExpressionNode(tested, pattern, pattern.SourceLocation), NativeSymbols.Bool))
			.ToList();
		
		if (tests.Count > 1)
		{
			foreach (var binding in tests.SelectMany(GetTrueBindings))
				Diagnostics.Add(new(DiagnosticSeverity.Error, binding.Identifier.SourceLocation,
					"Cannot bind names in arms with several patterns"));
		}
		
		var test = tests.Aggregate((left, right) => Combine(left, right, TokenType.OpBarBar));
		List<ResolvedPattern> matchesAll = [new ResolvedPattern(null, []) { Record = NativeSymbols.Bool }];
		if (guard is null)
			return (matchesAll, test);
		
		var condition = WithNarrowings(test, true,
			() => VisitInScope(guard, GetTrueBindings(test), new(NativeSymbols.Bool, false)));
		
		return (matchesAll, Combine(test, condition, TokenType.OpAmpersandAmpersand));
	}
	
	private static ResolvedBinaryOpExpressionNode Combine(IResolvedExpressionNode left, IResolvedExpressionNode right,
		TokenType op) =>
		new(left, right, new NativeImpl(op, NativeSymbols.Bool, NativeSymbols.Bool, NativeSymbols.Bool), right.Syntax);
	
	private bool IsInLambda(MetadataLoop loop, ISyntaxNode node, string name)
	{
		if (CurrentResolutionContext.ContainingFunction?.Symbol == loop.Owner)
			return false;
		
		Diagnostics.Add(new(DiagnosticSeverity.Error, node.SourceLocation, $"Cannot use '{name}' in lambdas"));
		return true;
	}
	
	private bool DependsOnField(TypeSymbol type) =>
		TypePool.IsMetadataType(type) || _fieldTypeLoops.Keys.Any(parameter => Mentions(type, parameter));
	
	private void RecordLoopVariable(IExpressionNode syntax, IResolvedExpressionNode value)
	{
		if (syntax is VarExpressionNode variable && value is ResolvedVarExpressionNode
		    {
			    Symbol: LocalVariableSymbol local
		    })
			RecordName?.Invoke(variable.Identifier, local);
	}
}