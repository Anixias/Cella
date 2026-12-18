using Celvi.Core.Binding;
using Celvi.Core.Binding.Conversions;
using Celvi.Core.Lowering;
using Celvi.Core.Symbols;
using Celvi.Core.Text;
using LLVMSharp.Interop;

namespace Celvi.Core.CodeGen;

public sealed unsafe partial class CodeGenerator
{
	private LLVMValueRef EmitCall(CallValue v, LLVMBuilderRef builder)
	{
		var info = SubstituteFunction(v.Function);
		if (!IsActive(info.Symbol))
			return info.Signature.ReturnType == NativeSymbols.Void
				? default
				: EmitZeroed(builder, info.Signature.ReturnType, "erased");
		
		if (FindDynDispatch(info) is { } dyn)
			return EmitDynCall(info, dyn, v, builder);
		
		LLVMValueRef[] args = [..v.Arguments.Select(a => EmitValue(a, builder))];
		return EmitResolvedCall(info, args, v.SourceLocation, builder);
	}
	
	private LLVMValueRef EmitResolvedCall(FunctionInfo info, LLVMValueRef[] args, SourceLocation location,
		LLVMBuilderRef builder)
	{
		switch (FindWitness(info))
		{
			case NativeWitness native:
				return EmitNativeWitness(info, native, [..args], location, builder);
			
			case ConversionWitness conversion:
				return EmitConversionWitness(info, conversion.Conversion, [..args], location, builder);
			
			case SelfConversionWitness conversion:
				return EmitSelfConversionWitness(info, conversion.Conversion, [..args], location, builder);
		}
		
		GetFunctionValue(info);
		var function = current.Functions[info];
		if (function.CSignature is not { } signature)
			return BuildInternalCall(builder, function.FunctionType, function.FunctionValue, info.Signature.ReturnType,
				[], [..args]);
		
		return EmitCCall(signature, function.FunctionType, function.FunctionValue, info.Signature.ParameterTypes,
			info.Signature.ReturnType, [..args], builder);
	}
	
	private LLVMValueRef EmitIndirectCall(IndirectCallValue v, LLVMBuilderRef builder)
	{
		if (FindBoundMethod(v.Target) is { } method)
			return EmitBoundMethodCall(v, method, builder);
		
		var functionType = (FunctionType)Substitute(v.FunctionType);
		if (FindKnownLambda(v.Target) is var (lambdaType, source))
			return EmitLambdaCall(v, lambdaType, source, builder);
		
		var target = EmitValue(v.Target, builder);
		var args = v.Arguments.Select(a => EmitValue(a, builder)).ToList();
		
		if (!functionType.IsExternal)
		{
			var parameterTypes = functionType.ParameterTypes
				.Select(MapValueType);
			
			var codeType = CreateInternalFunctionType(functionType.ReturnType, [OpaquePointer], parameterTypes);
			var code = builder.BuildExtractValue(target, 0, "code");
			var environment = builder.BuildExtractValue(target, 1, "env");
			return BuildInternalCall(builder, codeType, code, functionType.ReturnType, [environment], args);
		}
		
		var signature = ClassifyC(functionType.ParameterTypes, functionType.ReturnType);
		return EmitCCall(signature, signature.CreateFunctionType(functionType.IsVariadic), target,
			functionType.ParameterTypes, functionType.ReturnType, args, builder);
	}
	
	private (FunctionType Lambda, Value Source)? FindKnownLambda(Value target)
	{
		if (target is ConversionValue { Conversion: CallableConversion conversion } converted &&
		    Substitute(conversion.From) is FunctionType { Lambda: not null } converting)
			return (converting, converted.Source);
		
		return Substitute(target.Type) is FunctionType { Lambda: not null } lambda ? (lambda, target) : null;
	}
	
	private LLVMValueRef EmitLambdaCall(IndirectCallValue v, FunctionType lambdaType, Value source,
		LLVMBuilderRef builder)
	{
		var lambda = lambdaType.Lambda!.Value;
		EmitValue(source, builder);
		LLVMValueRef[] args = [..v.Arguments.Select(a => EmitValue(a, builder))];
		GetFunctionValue(lambda);
		var known = current.Functions[lambda];
		if (known.CSignature is { } signature)
			return EmitCCall(signature, known.FunctionType, known.FunctionValue, lambda.Signature.ParameterTypes,
				lambda.Signature.ReturnType, [..args], builder);
		
		var result = BuildInternalCall(builder, known.FunctionType, known.FunctionValue, lambdaType.ReturnType,
			[], [..args]);
		
		var expected = Substitute(v.Type);
		if (expected == NativeSymbols.Void)
			DropDiscarded(lambdaType.ReturnType, result, builder);
		
		return lambdaType.ReturnType is NeverType && expected is not NeverType && expected != NativeSymbols.Void
			? MapValueType(expected).Undef
			: result;
	}
	
	private LLVMValueRef EmitCCall(CSignature signature, LLVMTypeRef functionType, LLVMValueRef callee,
		IReadOnlyList<TypeSymbol> parameterTypes, TypeSymbol returnType, List<LLVMValueRef> args,
		LLVMBuilderRef builder)
	{
		for (var i = 0; i < signature.Parameters.Length; i++)
			args[i] = PassCArgument(signature.Parameters[i], parameterTypes[i], args[i], builder);
		
		var returnSlot = default(LLVMValueRef);
		if (signature.Return.Kind == CPassKind.Indirect)
		{
			returnSlot = BuildIndirectSlot(builder, signature.Return.Type);
			args.Insert(0, returnSlot);
		}
		
		var result = builder.BuildCall2(functionType, callee, args.ToArray());
		AddCAttributes(result, signature, true);
		if (returnType is NeverType)
			AddAttribute(result, LLVMAttributeIndex.LLVMAttributeFunctionIndex,
				CreateEnumAttribute(result, "noreturn", 0),
				true);
		
		switch (signature.Return.Kind)
		{
			case CPassKind.Coerced:
			{
				var slot = BuildEntryAlloca(builder, signature.Return.Type, "coerce");
				builder.BuildStore(result, slot);
				return IsLarge(returnType) ? slot : builder.BuildLoad2(MapTypeSymbol(returnType), slot);
			}
			
			case CPassKind.Indirect:
				AddSretAttribute(result, signature.Return.Type, true);
				return IsLarge(returnType) ? returnSlot : builder.BuildLoad2(signature.Return.Type, returnSlot);
			
			default:
				return result;
		}
	}
	
	private LLVMValueRef PassCArgument(CPass pass, TypeSymbol type, LLVMValueRef value, LLVMBuilderRef builder)
	{
		switch (pass.Kind)
		{
			case CPassKind.Coerced:
			{
				var slot = BuildEntryAlloca(builder, pass.Type, "coerce");
				StoreValue(builder, type, value, slot);
				return builder.BuildLoad2(pass.Type, slot);
			}
			
			case CPassKind.Indirect:
			{
				var copy = BuildIndirectSlot(builder, pass.Type);
				StoreValue(builder, type, value, copy);
				return copy;
			}
			
			default:
				return value;
		}
	}
	
	private LLVMValueRef ReceiveCArgument(CPass pass, TypeSymbol type, LLVMValueRef value, LLVMBuilderRef builder)
	{
		switch (pass.Kind)
		{
			case CPassKind.Coerced:
			{
				var slot = BuildEntryAlloca(builder, pass.Type, "coerce");
				builder.BuildStore(value, slot);
				return IsLarge(type) ? slot : builder.BuildLoad2(MapTypeSymbol(type), slot);
			}
			
			case CPassKind.Indirect:
				return IsLarge(type) ? value : builder.BuildLoad2(MapTypeSymbol(type), value);
			
			default:
				return value;
		}
	}
	
	private static LLVMValueRef BuildIndirectSlot(LLVMBuilderRef builder, LLVMTypeRef type)
	{
		var slot = BuildEntryAlloca(builder, type, "indirect");
		slot.Alignment = Math.Max(slot.Alignment, 16);
		return slot;
	}
	
	private CSignature ClassifyC(IEnumerable<TypeSymbol> parameterTypes, TypeSymbol returnType) => _cAbi.Classify(
		parameterTypes.Select(type => (MapTypeSymbol(type), GetCExtension(type))),
		(MapTypeSymbol(returnType), GetCExtension(returnType)));
	
	private CExtension GetCExtension(TypeSymbol type) => Substitute(type) switch
	{
		PrimitiveType { Kind: PrimitiveTypeKind.Bool } => CExtension.Zero,
		IntegerType { Kind: PrimitiveTypeKind.Int8 or PrimitiveTypeKind.Int16 } when _cAbi.ExtendsSmallIntegers =>
			CExtension.Sign,
		IntegerType { Kind: PrimitiveTypeKind.UInt8 or PrimitiveTypeKind.UInt16 } when _cAbi.ExtendsSmallIntegers =>
			CExtension.Zero,
		_ => CExtension.None
	};
	
	private static void AddSretAttribute(LLVMValueRef value, LLVMTypeRef type, bool isCall)
	{
		using var name = new MarshaledString("sret");
		var kind = LLVM.GetEnumAttributeKindForName(name, (nuint)name.Length);
		var attribute = LLVM.CreateTypeAttribute((LLVMOpaqueContext*)type.Context.Handle, kind,
			(LLVMOpaqueType*)type.Handle);
		
		if (isCall)
			LLVM.AddCallSiteAttribute((LLVMOpaqueValue*)value.Handle, (LLVMAttributeIndex)1, attribute);
		else
			LLVM.AddAttributeAtIndex((LLVMOpaqueValue*)value.Handle, (LLVMAttributeIndex)1, attribute);
	}
	
	private static LLVMValueRef BuildFunctionValue(LLVMTypeRef type, LLVMValueRef code, LLVMValueRef environment,
		LLVMBuilderRef builder)
	{
		var value = builder.BuildInsertValue(type.Undef, code, 0, "function");
		return builder.BuildInsertValue(value, environment, 1, "function");
	}
	
	private LLVMValueRef GetExternalCallThunk(FunctionType external, FunctionType signature)
	{
		var name = $"call${Mangling.MangleTypeName(external, _modules)}";
		if (signature.ReturnType != external.ReturnType)
			name += $"${Mangling.MangleTypeName(signature, _modules)}";
		
		return GetCallThunk(name, signature, external.ReturnType,
			(builder, environment, args) => EmitExternalCall(external, environment, args, builder));
	}
	
	private LLVMValueRef GetCallEntry(ClosureType closure, FunctionType target)
	{
		var code = GetFunctionValue(closure.Function);
		var returned = closure.Signature.ReturnType;
		if (!FunctionType.DiscardsResult(returned, target))
			return code;
		
		var known = current.Functions[closure.Function];
		return GetCallThunk($"{code.Name}$discard", target, returned, (builder, environment, args) =>
			BuildInternalCall(builder, known.FunctionType, code, returned, [environment], args));
	}
	
	private LLVMValueRef GetStoredCallThunk(FunctionType signature, FunctionType stored) => GetCallThunk(
		$"call${Mangling.MangleTypeName(signature, _modules)}${Mangling.MangleTypeName(stored, _modules)}", signature,
		stored.ReturnType, (builder, environment, args) =>
		{
			if (stored.IsExternal)
				return EmitExternalCall(stored, builder.BuildLoad2(OpaquePointer, environment, "function"), args,
					builder);
			
			var function = builder.BuildLoad2(MapTypeSymbol(stored), environment, "function");
			var codeType = CreateInternalFunctionType(stored.ReturnType, [OpaquePointer], MapCallParameters(stored));
			return BuildInternalCall(builder, codeType, builder.BuildExtractValue(function, 0, "code"),
				stored.ReturnType, [builder.BuildExtractValue(function, 1, "env")], args);
		});
	
	private LLVMValueRef GetCallThunk(string name, FunctionType signature, TypeSymbol calledReturnType,
		Func<LLVMBuilderRef, LLVMValueRef, LLVMValueRef[], LLVMValueRef> emitCall)
	{
		var existing = current.Module.GetNamedFunction(name);
		if (existing.Handle != nint.Zero)
			return existing;
		
		LLVMTypeRef[] parameterTypes = [..MapCallParameters(signature)];
		var thunk = current.Module.AddFunction(name,
			CreateInternalFunctionType(signature.ReturnType, [OpaquePointer], parameterTypes));
		
		thunk.Linkage = LLVMLinkage.LLVMInternalLinkage;
		using var builder = CreateGeneratedBuilder(thunk, name, SourceLocation.None);
		var result = emitCall(builder, thunk.GetParam(0),
			[..parameterTypes.Select((_, i) => thunk.GetParam((uint)i + 1))]);
		
		EmitThunkReturn(thunk, signature.ReturnType, calledReturnType, result, builder);
		return thunk;
	}
	
	private IEnumerable<LLVMTypeRef> MapCallParameters(FunctionType signature) =>
		signature.ParameterTypes.Select(MapValueType);
	
	private LLVMValueRef EmitExternalCall(FunctionType external, LLVMValueRef function, LLVMValueRef[] args,
		LLVMBuilderRef builder)
	{
		var signature = ClassifyC(external.ParameterTypes, external.ReturnType);
		return EmitCCall(signature, signature.CreateFunctionType(false), function, external.ParameterTypes,
			external.ReturnType, [..args], builder);
	}
}