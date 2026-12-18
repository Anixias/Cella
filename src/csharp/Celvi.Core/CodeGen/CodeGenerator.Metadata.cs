using System.Numerics;
using System.Text;
using Celvi.Core.Binding.Constants;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Lowering;
using Celvi.Core.Symbols;
using Celvi.Diagnostics;
using LLVMSharp.Interop;

namespace Celvi.Core.CodeGen;

public sealed partial class CodeGenerator
{
	private sealed record ActiveItem
	(
		int Index,
		string Name,
		FieldSymbol? Field,
		EnumCaseSymbol? Case,
		TypeSymbol? Type
	);
	
	private readonly Dictionary<MetadataLoop, ActiveItem> _activeItems = [];
	
	private List<ActiveItem> FindItems(MetadataLoop loop, TypeSymbol described) => loop.Kind switch
	{
		MetadataListKind.Fields =>
		[
			.._typePool.GetRecordFields(described, loop.View).Select((field, k) =>
				new ActiveItem(k, field.Name, field, null, _typePool.GetTypeOfMember(field)))
		],
		MetadataListKind.Cases => described is EnumSymbol enumType
			? [..enumType.Cases.Select(static (enumCase, k) => new ActiveItem(k, enumCase.Name, null, enumCase, null))]
			: [],
		_ =>
		[
			..described.TypeArguments.Select(static (argument, k) =>
				new ActiveItem(k, argument.Name, null, null, argument))
		]
	};
	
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
		
		var items = FindItems(loop, described);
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
			
			substitution = copySubstitution;
			_activeItems[loop] = items[k];
			AllocateLocals(blocks.Where(block => !nestedBlocks.Contains(block)), builder);
			var reachable = FindReachableInCopy(region);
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
	
	private bool? FoldMetadata(Value value)
	{
		if (value is not MetadataValue metadata)
			return null;
		
		if (metadata is { Kind: MetadataKind.AttributeTest, Loop: null, Described: not null })
			return FindAttribute(null, metadata) is not null;
		
		if (metadata.Loop is not { } loop || !_activeItems.TryGetValue(loop, out var active))
			return null;
		
		return metadata.Kind switch
		{
			MetadataKind.HasItem => true,
			MetadataKind.FieldIsWritable => loop.View.CanWrite(Substitute(loop.Described), active.Field!),
			MetadataKind.AttributeTest => FindAttribute(active, metadata) is not null,
			MetadataKind.TraitTest => Substitute(metadata.Tested!) is TraitType trait &&
			                          _typePool.Conforms(Substitute(loop.ItemType), trait),
			_ => null
		};
	}
	
	private AttributeValue? FindAttribute(ActiveItem? active, MetadataValue metadata)
	{
		var tested = Substitute(metadata.Tested!);
		var attributes = active switch
		{
			{ Field: { } field } => _typePool.GetAttributes(field),
			{ Case: { } enumCase } => _typePool.GetAttributes(enumCase),
			_ when metadata.Described is { } owner => _typePool.GetAttributes(Substitute(owner)),
			_ => []
		};
		
		return attributes.FirstOrDefault(attribute => attribute.Type == tested);
	}
	
	private LLVMValueRef EmitName(TypeSymbol type, string name)
	{
		if (type != NativeSymbols.CStr)
			return EmitConstant(CreateStr(name));
		
		var bytes = new byte[Encoding.UTF8.GetByteCount(name) + 1];
		Encoding.UTF8.GetBytes(name, bytes);
		return EmitConstant(new ConstantValue(NativeSymbols.CStr, bytes));
	}
	
	private LLVMValueRef EmitMetadata(MetadataValue v)
	{
		if (FoldMetadata(v) is { } folded)
			return folded ? _true : _false;
		
		var active = v.Loop is { } loop ? _activeItems[loop] : null;
		return v.Kind switch
		{
			MetadataKind.TypeName => EmitName(v.Type, Substitute(v.Described!).Name),
			MetadataKind.ListLength => EmitIntegerConstant(new IntegerConstant(v.Type,
				_typePool.CountItems(Substitute(v.Described!), v.ListKind, v.View!))),
			MetadataKind.ItemName => EmitName(v.Type, active!.Name),
			MetadataKind.ItemIndex => EmitIntegerConstant(new IntegerConstant(v.Type, new BigInteger(active!.Index))),
			MetadataKind.CaseValue => EmitStaticConstant(new EnumConstant(Substitute(v.Type), active!.Case!, [])),
			MetadataKind.AttributeAddress => FindAttribute(active, v) is { } attribute
				? GetConstantStorage(attribute.Type, attribute.Value)
				: LLVMValueRef.CreateConstNull(MapTypeSymbol(v.Type)),
			_ => throw new InvalidOperationException()
		};
	}
}