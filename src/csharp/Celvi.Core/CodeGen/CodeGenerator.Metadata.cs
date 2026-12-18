using System.Numerics;
using System.Text;
using Celvi.Core.Binding;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Lowering;
using Celvi.Core.Symbols;
using Celvi.Diagnostics;
using LLVMSharp.Interop;

namespace Celvi.Core.CodeGen;

public sealed partial class CodeGenerator
{
	private readonly Dictionary<MetadataLoop, MetadataItem> _activeItems = [];
	
	private EnumPayloadValue? ExpandPayload(AccessValue v) =>
		v.Member is LoopFieldSymbol { Loop: { CaseLoop: { } caseLoop } loop }
			? new EnumPayloadValue(_activeItems[loop].Type!, v.Target, _activeItems[caseLoop].Case!,
				_activeItems[loop].Index, v.SourceLocation)
			: null;
	
	private LLVMValueRef EmitCaseTest(MetadataValue v, MetadataItem active, LLVMBuilderRef builder)
	{
		var enumType = (EnumSymbol)Substitute(v.Subject!.Type);
		var tagType = _typePool.GetTagType(enumType);
		var tag = EmitValue(new EnumTagValue(tagType, v.Subject, v.SourceLocation), builder);
		var caseTag = EmitIntegerConstant(new IntegerConstant(tagType, _typePool.GetCaseValue(enumType, active.Case!)));
		return builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, tag, caseTag, "is_case");
	}
	
	private LLVMValueRef EmitCaseValue(MetadataValue v, MetadataItem active, LLVMBuilderRef builder)
	{
		var enumType = (EnumSymbol)Substitute(v.Type);
		var enumCase = active.Case!;
		var payload = _typePool.GetPayloadTypes(enumType, enumCase).Select(static type => new DefaultValue(type));
		return EmitValue(new EnumValue(enumType, enumCase, payload, v.SourceLocation), builder);
	}
	
	private static MetadataValue? FindBoundMethod(Value target) => target switch
	{
		ConversionValue
			{
				Source: MetadataValue { Kind: MetadataKind.BoundMethod or MetadataKind.BoundSetter } method
			} =>
			method,
		MetadataValue { Kind: MetadataKind.BoundMethod or MetadataKind.BoundSetter } method => method,
		_ => null
	};
	
	private LLVMValueRef EmitBoundMethodCall(IndirectCallValue call, MetadataValue method, LLVMBuilderRef builder)
	{
		var item = _activeItems[method.Loop!];
		var function = method.Kind == MetadataKind.BoundSetter ? item.Setter!.Value : FindItemFunction(method, item);
		return EmitValue(new CallValue(function, [method.Subject!, ..call.Arguments], call.SourceLocation), builder);
	}
	
	private BigInteger CountListItems(MetadataValue v, MetadataItem? active) => v.ListKind switch
	{
		MetadataListKind.Parameters or MetadataListKind.TypeParameters =>
			TypePool.CountFunctionItems(active!.Function!.Value, v.ListKind),
		MetadataListKind.Payload => active!.Case!.Fields.Length,
		_ => _typePool.CountItems(Substitute(v.Described!), v.ListKind, v.View!)
	};
	
	private FunctionInfo FindItemFunction(MetadataValue v, MetadataItem item) =>
		v.Described is { } standIn && v.Loop!.FindInstantiation(standIn) is { } instantiation
			? _typePool.InstantiateItem(Substitute(v.Loop.Described), item.Function!.Value,
				[..instantiation.Arguments.Select(Substitute)])!.Value
			: item.Function!.Value;
	
	private static List<MetadataLoopRegion> FindOutermostRegions(IEnumerable<MetadataLoopRegion> regions)
	{
		var list = regions.ToList();
		return [..list.Where(region => !list.Any(other => other != region && other.Blocks.Contains(region.Head)))];
	}
	
	private void EmitMetadataLoop(LoweredFunction function, MetadataLoopRegion region,
		Dictionary<BasicBlock, LLVMBasicBlockRef> outerMap, LLVMBuilderRef builder)
	{
		var loop = region.Loop;
		var entry = outerMap[region.Head];
		var done = ((ConditionalBranchTerminator)region.Head.Terminator).FalseTarget;
		var described = Substitute(loop.Described);
		if (loop.Kind == MetadataListKind.Fields && described is RecordSymbol { IsUnion: true })
			Diagnostics.Add(new(DiagnosticSeverity.Error, region.Head.Terminator.SourceLocation,
				"Cannot list the fields of unions"));
		
		var items = _typePool.FindItems(loop, described, _activeItems);
		var blocks = function.Blocks.Where(region.Blocks.Contains).ToList();
		var nested = FindOutermostRegions(function.MetadataLoops.Where(other =>
			other != region && region.Blocks.Contains(other.Head)));
		
		var nestedBlocks = nested.SelectMany(static other => other.Blocks).ToHashSet();
		var functionValue = entry.Parent;
		var heads = items.Select((_, k) => _context.AppendBasicBlock(functionValue, $"{region.Head.Label}.{k}"))
			.ToList();
		
		builder.PositionAtEnd(entry);
		builder.BuildBr(heads.Count > 0 ? heads[0] : outerMap[done]);
		
		var outerSubstitution = substitution;
		for (var k = 0; k < items.Count; k++)
		{
			var map = new Dictionary<BasicBlock, LLVMBasicBlockRef>(outerMap);
			foreach (var block in blocks.Where(block => block != region.Head &&
			                                            (!nestedBlocks.Contains(block) ||
			                                             nested.Any(other => other.Head == block))))
				map[block] = _context.AppendBasicBlock(functionValue, $"{block.Label}.{k}");
			
			map[region.Head] = k + 1 < heads.Count ? heads[k + 1] : outerMap[done];
			var copySubstitution = new Dictionary<TypeParameterSymbol, TypeSymbol>(outerSubstitution);
			if (items[k].Type is { } itemType)
			{
				copySubstitution[loop.ItemType] = itemType;
				foreach (var narrowed in loop.Narrowed)
					copySubstitution[narrowed] = itemType;
			}
			
			if (items[k].ValueType is { } valueType)
				copySubstitution[loop.ValueType] = valueType;
			
			foreach (var instantiation in loop.Instantiations)
			{
				if (items[k].Function is not { } item ||
				    _typePool.InstantiateItem(described, item,
					    [..instantiation.Arguments.Select(Substitute)]) is not { } instance)
					continue;
				
				var instanceType = _typePool.GetListedFunctionType(instance);
				copySubstitution[instantiation.StandIn] = instanceType;
				foreach (var narrowed in instantiation.Narrowed)
					copySubstitution[narrowed] = instanceType;
			}
			
			substitution = copySubstitution;
			_activeItems[loop] = items[k];
			var reachable = FindReachableInCopy(region);
			AllocateLocals(blocks.Where(block => !nestedBlocks.Contains(block) && reachable.Contains(block)), builder);
			foreach (var block in blocks)
			{
				if (nestedBlocks.Contains(block))
				{
					if (nested.FirstOrDefault(other => other.Head == block) is not { } inner)
						continue;
					
					if (reachable.Contains(block))
						EmitMetadataLoop(function, inner, map, builder);
					else
					{
						builder.PositionAtEnd(map[block]);
						builder.BuildUnreachable();
					}
					
					continue;
				}
				
				builder.PositionAtEnd(block == region.Head ? heads[k] : map[block]);
				if (!reachable.Contains(block))
				{
					builder.BuildUnreachable();
					continue;
				}
				
				EnterBlock(block);
				foreach (var instruction in block.Instructions)
					EmitInstruction(builder, instruction);
				
				EmitTerminator(builder, block.Terminator, map);
			}
			
			_activeItems.Remove(loop);
		}
		
		substitution = outerSubstitution;
	}
	
	private void AllocateLocals(IEnumerable<BasicBlock> blocks, LLVMBuilderRef builder)
	{
		foreach (var local in blocks.SelectMany(static block => block.Instructions).OfType<LocalVarInstruction>())
			current.Variables[new(local.Symbol, local.Symbol.Type)] = IsStoredConstant(local)
				? GetConstantStorage(local.Symbol.Type, ((FoldedValue)local.Initializer).Constant)
				: BuildEntryAlloca(builder, MapTypeSymbol(local.Symbol.Type), local.Symbol.Name);
	}
	
	private HashSet<BasicBlock> FindReachableInCopy(MetadataLoopRegion region)
	{
		var reachable = new HashSet<BasicBlock>();
		var pending = new Stack<BasicBlock>([region.Head]);
		while (pending.TryPop(out var block))
		{
			if (!region.Blocks.Contains(block) || !reachable.Add(block))
				continue;
			
			foreach (var successor in GetLiveSuccessors(block.Terminator, block == region.Head))
				pending.Push(successor);
		}
		
		return reachable;
	}
	
	private IEnumerable<BasicBlock> GetLiveSuccessors(IBlockTerminator terminator, bool isHead) => terminator switch
	{
		BranchTerminator branch when !isHead => [branch.Target],
		ConditionalBranchTerminator conditional => FoldMetadata(conditional.Condition) switch
		{
			true => [conditional.TrueTarget],
			false => [conditional.FalseTarget],
			null => [conditional.TrueTarget, conditional.FalseTarget]
		},
		SwitchTerminator switchTerminator =>
			switchTerminator.Cases.Select(static c => c.Target).Append(switchTerminator.DefaultTarget),
		_ => []
	};
	
	private bool? FoldMetadata(Value value) => value is MetadataValue metadata
		? _typePool.FoldMetadataTest(metadata.Kind, metadata.Loop,
			metadata.Loop is { } loop ? _activeItems.GetValueOrDefault(loop) : null, substitution, metadata.Tested,
			metadata.Described, metadata.IsConstantTest)
		: null;
	
	private LLVMValueRef EmitName(TypeSymbol type, string name)
	{
		if (type != NativeSymbols.CStr)
			return EmitConstant(CreateStr(name));
		
		var bytes = new byte[Encoding.UTF8.GetByteCount(name) + 1];
		Encoding.UTF8.GetBytes(name, bytes);
		return EmitConstant(new ConstantValue(NativeSymbols.CStr, bytes));
	}
	
	private LLVMValueRef EmitMetadata(MetadataValue v, LLVMBuilderRef builder)
	{
		if (FoldMetadata(v) is { } folded)
			return folded ? _true : _false;
		
		var active = v.Loop is { } loop ? _activeItems[loop] : null;
		return v.Kind switch
		{
			MetadataKind.TypeName => EmitName(v.Type, Substitute(v.Described!).Name),
			MetadataKind.ListLength => EmitIntegerConstant(new IntegerConstant(v.Type, CountListItems(v, active))),
			MetadataKind.ItemName => EmitName(v.Type, active!.Name),
			MetadataKind.ItemIndex => EmitIntegerConstant(new IntegerConstant(v.Type, new BigInteger(active!.Index))),
			MetadataKind.CaseValue => EmitCaseValue(v, active!, builder),
			MetadataKind.FunctionValue => EmitFunctionReference(FindItemFunction(v, active!), Substitute(v.Type)),
			MetadataKind.ConstantValue => EmitGlobalLoad(active!.Global!.Value, builder),
			MetadataKind.ArgumentValue => EmitIntegerConstant(new IntegerConstant(Substitute(v.Type),
				((ValueArgumentType)active!.Type!).Value)),
			MetadataKind.CaseTest => EmitCaseTest(v, active!, builder),
			MetadataKind.AttributeAddress => _typePool.FindAttribute(active,
				v.Described is { } owner ? Substitute(owner) : null, Substitute(v.Tested!)) is { } attribute
				? GetConstantStorage(attribute.Type, attribute.Value)
				: LLVMValueRef.CreateConstNull(MapTypeSymbol(v.Type)),
			_ => throw new InvalidOperationException()
		};
	}
}