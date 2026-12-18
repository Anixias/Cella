using Celvi.Core.Binding.Conversions;
using Celvi.Core.Binding.Nodes;
using Celvi.Core.Symbols;

namespace Celvi.Core.Lowering;

public sealed partial class Lowerer
{
	private sealed partial class FunctionLowerer
	{
		public void Visit(ResolvedMetadataLoopStatementNode node)
		{
			var id = NextLoopId();
			var location = node.Syntax.SourceLocation;
			var breakDepth = _activeScopes.Count;
			var scope = BeginScope(location, ScopeKind.Statement);
			var doneBlock = CreateBlock($"fields{id}_done");
			var exitBlock = CreateBlock($"fields{id}_exit");
			var outside = new HashSet<BasicBlock>(_function.Blocks);
			var headBlock = CreateBlock($"fields{id}_head");
			var bodyBlock = CreateBlock($"fields{id}_body");
			var latchBlock = CreateBlock($"fields{id}_latch");
			
			GetOrMakeBlock().SetTerminator(new BranchTerminator(headBlock, location));
			headBlock.SetTerminator(new ConditionalBranchTerminator(
				new MetadataValue(MetadataKind.HasItem, NativeSymbols.Bool, location) { Loop = node.Loop }, bodyBlock,
				doneBlock, location));
			
			currentBlock = bodyBlock;
			if (node.Index is { } index)
				Declare(GetOrMakeBlock(), new LocalVarInstruction(index,
					new MetadataValue(MetadataKind.ItemIndex, index.Type, location) { Loop = node.Loop }, location,
					scope.Id));
			
			LowerIteration(null, null, node.Body, exitBlock, latchBlock, node.Label, breakDepth);
			currentBlock?.FillTerminator(new BranchTerminator(latchBlock, location));
			latchBlock.SetTerminator(new BranchTerminator(headBlock, location));
			_function.MetadataLoops.Add(new(node.Loop, headBlock,
				[.._function.Blocks.Where(block => !outside.Contains(block))]));
			
			currentBlock = doneBlock;
			EndCurrentScope();
			doneBlock.SetTerminator(new BranchTerminator(exitBlock, location));
			ContinueWith(exitBlock);
		}
		
		public Value Visit(ResolvedMetadataExpressionNode node) =>
			new MetadataValue(node.Kind, node.Type, node.Syntax.SourceLocation)
			{
				Described = node.Described,
				Loop = node.Loop,
				Tested = node.Tested,
				ListKind = node.ListKind,
				View = node.View,
				Subject = node.Subject is { } subject ? VisitNode(subject) : null
			};
		
		public Value Visit(ResolvedTypeOfExpressionNode node) => new UndefValue(node.Type);
		
		private static bool IsMetadataTest(ResolvedPattern pattern) =>
			pattern.AttributeLoop is not null || pattern.AttributeOwner is not null || pattern.TraitLoop is not null ||
			pattern.CaseLoop is not null;
		
		private Value LowerMetadataTest(ResolvedIsExpressionNode node)
		{
			var location = node.Syntax.SourceLocation;
			var (test, bind) = PrepareMetadataTest(node);
			if (bind is null)
				return test;
			
			var resultSymbol = CreateTempSymbol(NativeSymbols.Bool, "is_result");
			GetOrMakeBlock().Instructions.Add(new LocalVarInstruction(resultSymbol, ConstantValue.False, location,
				CurrentScopeId));
			
			var result = new VariableValue(new(resultSymbol, NativeSymbols.Bool), location);
			var bindBlock = CreateBlock("is_bind");
			var mergeBlock = CreateBlock("is_merge");
			GetOrMakeBlock().SetTerminator(new ConditionalBranchTerminator(test, bindBlock, mergeBlock, location));
			currentBlock = bindBlock;
			bind();
			GetOrMakeBlock().Instructions.Add(new ExpressionInstruction(new AssignValue(NativeSymbols.Bool, result,
				ConstantValue.True, location)));
			
			GetOrMakeBlock().SetTerminator(new BranchTerminator(mergeBlock, location));
			ContinueWith(mergeBlock);
			return result;
		}
		
		private void LowerMetadataBranch(ResolvedIsExpressionNode node, BasicBlock trueBlock, BasicBlock falseBlock)
		{
			var location = node.Syntax.SourceLocation;
			var (test, bind) = PrepareMetadataTest(node);
			if (bind is null)
			{
				GetOrMakeBlock().SetTerminator(new ConditionalBranchTerminator(test, trueBlock, falseBlock, location));
				currentBlock = null;
				return;
			}
			
			var bindBlock = CreateBlock("is_bind");
			GetOrMakeBlock().SetTerminator(new ConditionalBranchTerminator(test, bindBlock, falseBlock, location));
			currentBlock = bindBlock;
			bind();
			GetOrMakeBlock().SetTerminator(new BranchTerminator(trueBlock, location));
			currentBlock = null;
		}
		
		private (Value Test, Action? Bind) PrepareMetadataTest(ResolvedIsExpressionNode node)
		{
			var location = node.Syntax.SourceLocation;
			var pattern = node.Pattern;
			var binding = pattern.TypeBinding;
			if (pattern.CaseLoop is { } caseLoop)
				return (new MetadataValue(MetadataKind.CaseTest, NativeSymbols.Bool, location)
				{
					Loop = caseLoop,
					Subject = LowerScrutinee(node.Value)
				}, null);
			
			if (pattern.AttributeLoop is not null || pattern.AttributeOwner is not null)
			{
				var attributeTest = new MetadataValue(MetadataKind.AttributeTest, NativeSymbols.Bool, location)
				{
					Loop = pattern.AttributeLoop,
					Described = pattern.AttributeOwner,
					Tested = pattern.TestedType
				};
				
				return (attributeTest, binding is null
					? null
					: () => Declare(GetOrMakeBlock(), new LocalVarInstruction(binding,
						new MetadataValue(MetadataKind.AttributeAddress, binding.Type, location)
						{
							Loop = pattern.AttributeLoop,
							Described = pattern.AttributeOwner,
							Tested = pattern.TestedType
						}, location, CurrentScopeId)));
			}
			
			var address = binding is null ? null : LowerDynAddress(node.Value);
			var traitTest = new MetadataValue(MetadataKind.TraitTest, NativeSymbols.Bool, location)
			{
				Loop = pattern.TraitLoop,
				Tested = pattern.TestedType,
				IsConstantTest = pattern.IsConstantTest
			};
			
			return (traitTest, binding is null || address is null
				? null
				: () => Declare(GetOrMakeBlock(), new LocalVarInstruction(binding,
					new ConversionValue(address,
						new FreeConversion(address.Type, binding.Type, ConversionKind.Implicit),
						location), location, CurrentScopeId)));
		}
	}
}