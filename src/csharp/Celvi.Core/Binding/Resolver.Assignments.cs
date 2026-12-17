using Celvi.Core.Binding.Nodes;
using Celvi.Core.Binding.Operations;
using Celvi.Core.Collections;
using Celvi.Core.Symbols;
using Celvi.Core.Syntax.Nodes;
using Celvi.Core.Text;
using Celvi.Diagnostics;

namespace Celvi.Core.Binding;

public sealed partial class Resolver
{
	private IResolvedExpressionNode ResolveCompoundAssignment(BinaryOpExpressionNode node, IResolvedExpressionNode left,
		bool isOwnStore)
	{
		if (ResolveDeclaredCompound(node, left) is { } declared)
			return node.Left is OwnExpressionNode own
				? Error(node, "Cannot use 'own' on compound assignments", CurrentTargetType, own.Keyword.SourceLocation)
				: declared;
		
		return ResolveCompoundOperation(node, left) is var (right, operation)
			? new ResolvedAssignmentExpressionNode(left.Type, left, node.Op, right, operation, node, isOwnStore)
			: new ResolvedInvalidExpressionNode(node, CurrentTargetType);
	}
	
	private (IResolvedExpressionNode Right, OperationImpl Operation)? ResolveCompoundOperation(
		BinaryOpExpressionNode node, IResolvedExpressionNode left)
	{
		var candidates = _operatorRegistry.GetBinaryCandidates(node.Op.Type)
			.Where(candidate => candidate.ReturnType == left.Type && candidate.ParameterTypes[0] == left.Type)
			.ToList();
		
		var rightTypes = candidates.Select(static candidate => candidate.ParameterTypes[1]).ToOrderedSet();
		var right = VisitNode(node.Right, rightTypes.Count == 1 ? rightTypes[0] : null);
		
		if (AnyInvalid(left, right))
			return null;
		
		var args = new[] { left, right };
		var resolutionSet = ResolveCallable(candidates, args, MaterializationMode.Overload);
		if (resolutionSet.Count != 1)
		{
			Diagnostics.Add(DiagnosticReporter.ReportBinaryOpMismatch(_operatorRegistry, left, node.Op, right,
				node.SourceLocation));
			
			return null;
		}
		
		var resolution = resolutionSet[0];
		var resolvedRight = ApplyArgumentResolution(args, resolution)[1];
		if (FindShiftRangeError(node.Op.Type, left.Type, resolvedRight) is { } rangeError)
		{
			Diagnostics.Add(rangeError);
			return null;
		}
		
		return (resolvedRight, (OperationImpl)resolution.Callable);
	}
	
	private IResolvedExpressionNode ResolvePropertyAssignment(BinaryOpExpressionNode node,
		ResolvedPropertyExpressionNode target, bool isOwnStore)
	{
		var member = GetMemberLocation(target.Syntax);
		if (isOwnStore)
			return RejectAssignment(node, new(DiagnosticSeverity.Error, node.Left.SourceLocation,
				"Cannot assign with 'own' except through pointers"));
		
		var reader = WithDefaultAccessor(target.Property, target.Owner, false);
		var property = WithDefaultAccessor(target.Property, target.Owner, true);
		if (property.Setter is not FunctionAccessor { Function: var setter })
			return RejectAssignment(node, new(DiagnosticSeverity.Error, target.Syntax.SourceLocation,
				"Cannot reassign read-only properties"));
		
		var read = node.Op.Type == TokenType.OpEqual ? null : (reader.Getter as FunctionAccessor)?.Function;
		if (target.Owner is DynType dyn && (!IsDynMember(setter) || read is not null && !IsDynMember(read)))
			return RejectAssignment(node, new(DiagnosticSeverity.Error, member,
				$"Cannot use '{property.Name}' through '{dyn.PointerName}'"));
		
		if (FindReceiverError(setter.Kind == FunctionKind.Free, target.Receiver) is { } setterError)
			return RejectAssignment(node, new(DiagnosticSeverity.Error, member, setterError));
		
		if (!CanAccess(target.Owner, setter))
			return RejectAssignment(node,
				DiagnosticReporter.ReportReadOnly(member, property.Name, DescribeAccessorScope(setter)));
		
		var setterInfo = GetFunctionInfo(setter, target.Owner, property.TraitArguments);
		var valueType = setterInfo.Signature.GetDeclaredType(setterInfo.Signature.ParameterTypes.Length - 1);
		if (node.Op.Type == TokenType.OpEqual)
			return CallAccessor(setter, target.Owner, property.TraitArguments, target.Receiver,
				[VisitNode(node.Right, valueType)], node);
		
		if (reader.Getter is not FunctionAccessor { Function: var getter })
			return RejectAssignment(node, new(DiagnosticSeverity.Error, member, "Cannot read write-only properties"));
		
		if (FindReceiverError(getter.Kind == FunctionKind.Free, target.Receiver) is { } getterError)
			return RejectAssignment(node, new(DiagnosticSeverity.Error, member, getterError));
		
		if (!CanAccess(target.Owner, getter))
			return RejectAssignment(node,
				DiagnosticReporter.ReportWriteOnly(member, property.Name, DescribeAccessorScope(getter)));
		
		var getterInfo = GetFunctionInfo(getter, target.Owner, reader.TraitArguments);
		var receiver = target.Receiver is { } place && (TakesMutSelf(getterInfo) || TakesMutSelf(setterInfo))
			? MakeWritable(place)
			: target.Receiver;
		
		var current = CallAccessor(getter, target.Owner, reader.TraitArguments, receiver, [], target.Syntax);
		if (current.Type == valueType && ResolveDeclaredCompound(node, current) is { } declared)
		{
			if (declared is not ResolvedFunctionCallExpressionNode { Arguments: [_, var value] } call)
				return declared;
			
			TrackFunctionUse(setterInfo, node);
			return new ResolvedPropertyAssignmentExpressionNode(getterInfo, setterInfo, receiver, node.Op, value, null,
				node)
			{
				Compound = call.Function
			};
		}
		
		if (current.Type != valueType || ResolveCompoundOperation(node, current) is not var (right, operation))
			return new ResolvedInvalidExpressionNode(node, CurrentTargetType);
		
		TrackFunctionUse(setterInfo, node);
		return new ResolvedPropertyAssignmentExpressionNode(getterInfo, setterInfo, receiver, node.Op, right,
			operation, node);
	}
	
	private ResolvedInvalidExpressionNode RejectAssignment(BinaryOpExpressionNode node, Diagnostic diagnostic)
	{
		VisitNode(node.Right, null);
		return Error(node, diagnostic, CurrentTargetType);
	}
}