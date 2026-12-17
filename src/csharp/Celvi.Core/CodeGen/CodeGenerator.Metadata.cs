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
	private sealed record ActiveField(FieldSymbol Field, int Index);
	
	private readonly Dictionary<FieldLoop, ActiveField> _activeFields = [];
	
	private static List<FieldLoopRegion> FindOutermostRegions(IEnumerable<FieldLoopRegion> regions)
	{
		var list = regions.ToList();
		return [..list.Where(region => !list.Any(other => other != region && other.Blocks.Contains(region.Head)))];
	}
	
	private void EmitFieldLoop(LoweredFunction function, FieldLoopRegion region,
		Dictionary<BasicBlock, LLVMBasicBlockRef> outerMap, LLVMBuilderRef builder)
	{
		var loop = region.Loop;
		var entry = outerMap[region.Head];
		var done = ((ConditionalBranchTerminator)region.Head.Terminator).FalseTarget;
		var described = Substitute(loop.Described);
		if (described is RecordSymbol { IsUnion: true })
			Diagnostics.Add(new(DiagnosticSeverity.Error, region.Head.Terminator.SourceLocation,
				"Cannot list the fields of unions"));
		
		var fields = _typePool.GetRecordFields(described).ToList();
		var blocks = function.Blocks.Where(region.Blocks.Contains).ToList();
		var nested = FindOutermostRegions(function.FieldLoops.Where(other =>
			other != region && region.Blocks.Contains(other.Head)));
		
		var nestedBlocks = nested.SelectMany(static other => other.Blocks).ToHashSet();
		var functionValue = entry.Parent;
		var heads = fields.Select((_, k) => _context.AppendBasicBlock(functionValue, $"{region.Head.Label}.{k}"))
			.ToList();
		
		builder.PositionAtEnd(entry);
		builder.BuildBr(heads.Count > 0 ? heads[0] : outerMap[done]);
		
		var outerSubstitution = substitution;
		for (var k = 0; k < fields.Count; k++)
		{
			var fieldType = _typePool.GetTypeOfMember(fields[k]);
			var map = new Dictionary<BasicBlock, LLVMBasicBlockRef>(outerMap);
			foreach (var block in blocks.Where(block => block != region.Head &&
			                                            (!nestedBlocks.Contains(block) ||
			                                             nested.Any(other => other.Head == block))))
				map[block] = _context.AppendBasicBlock(functionValue, $"{block.Label}.{k}");
			
			map[region.Head] = k + 1 < heads.Count ? heads[k + 1] : outerMap[done];
			var copySubstitution = new Dictionary<TypeParameterSymbol, TypeSymbol>(outerSubstitution)
			{
				[loop.FieldType] = fieldType
			};
			
			foreach (var narrowed in loop.Narrowed)
				copySubstitution[narrowed] = fieldType;
			
			substitution = copySubstitution;
			_activeFields[loop] = new(fields[k], k);
			AllocateLocals(blocks.Where(block => !nestedBlocks.Contains(block)), builder);
			var reachable = FindReachableInCopy(region);
			foreach (var block in blocks)
			{
				if (nestedBlocks.Contains(block))
				{
					if (nested.FirstOrDefault(other => other.Head == block) is not { } inner)
						continue;
					
					if (reachable.Contains(block))
						EmitFieldLoop(function, inner, map, builder);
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
			
			_activeFields.Remove(loop);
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
	
	private HashSet<BasicBlock> FindReachableInCopy(FieldLoopRegion region)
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
		if (value is not MetadataValue { Loop: { } loop } metadata ||
		    !_activeFields.TryGetValue(loop, out var active))
			return null;
		
		return metadata.Kind switch
		{
			MetadataKind.HasField => true,
			MetadataKind.AttributeTest => FindAttribute(active, metadata) is not null,
			MetadataKind.TraitTest => Substitute(metadata.Tested!) is TraitType trait &&
			                          _typePool.Conforms(Substitute(loop.FieldType), trait),
			_ => null
		};
	}
	
	private FieldAttribute? FindAttribute(ActiveField active, MetadataValue metadata)
	{
		var tested = Substitute(metadata.Tested!);
		return _typePool.GetFieldAttributes(active.Field).FirstOrDefault(attribute => attribute.Type == tested);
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
		
		var active = v.Loop is { } loop ? _activeFields[loop] : null;
		return v.Kind switch
		{
			MetadataKind.TypeName => EmitName(v.Type, Substitute(v.Described!).Name),
			MetadataKind.FieldCount => EmitIntegerConstant(new IntegerConstant(v.Type,
				_typePool.GetRecordFields(Substitute(v.Described!)).Count())),
			MetadataKind.FieldName => EmitName(v.Type, active!.Field.Name),
			MetadataKind.FieldIndex => EmitIntegerConstant(new IntegerConstant(v.Type, new BigInteger(active!.Index))),
			MetadataKind.AttributeAddress when FindAttribute(active!, v) is { } attribute =>
				GetConstantStorage(attribute.Type, attribute.Value),
			_ => throw new InvalidOperationException()
		};
	}
}