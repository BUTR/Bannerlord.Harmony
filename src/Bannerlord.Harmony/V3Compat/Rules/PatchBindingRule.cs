using HarmonyLib;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Bannerlord.Harmony.V3Compat.Rules;

/// <summary>
/// Mirrors the parameter binding checks Harmony 3 runs when it emits a prefix, postfix or finalizer call
/// (MethodCreatorTools.EmitCallParameter, MethodCreator.EmitPostfixes/EmitFinalizers in 3.0.0-rc.9).
/// Checks that Harmony 2.4.3 already performs (prefix return type, __state mismatch, __result assignability,
/// unknown argument names) are not repeated: such patches cannot be applied today, so they never show up here.
/// </summary>
internal sealed class PatchBindingRule : IPatchedMethodRule
{
    private enum PatchKind { Prefix, Postfix, Finalizer }

    private sealed class Context
    {
        public readonly MethodBase Original;
        public readonly Type ReceiverType;
        public readonly Type? ReceiverStorage;
        public readonly Type ReturnType;
        public readonly ParameterInfo[] Parameters;
        public readonly string[] ParameterNames;

        public Context(MethodBase original, Type declaringType)
        {
            Original = original;
            ReceiverType = declaringType;
            ReceiverStorage = original.IsStatic ? null : declaringType.IsValueType ? declaringType.MakeByRefType() : declaringType;
            ReturnType = original is MethodInfo methodInfo ? methodInfo.ReturnType : typeof(void);
            Parameters = original.GetParameters();
            ParameterNames = Parameters.Select(x => x.Name ?? string.Empty).ToArray();
        }
    }

    // HarmonyArgument.Mode is internal in Harmony 2.4.3
    private static readonly PropertyInfo? HarmonyArgumentMode = typeof(HarmonyArgument).GetProperty("Mode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    public IEnumerable<CompatIssue> Check(MethodBase original, PatchSet patches)
    {
        if (original.DeclaringType is not { } declaringType)
            return [];

        var context = new Context(original, declaringType);
        var issues = new List<CompatIssue>();
        foreach (var patch in patches.Prefixes) CheckPatch(context, patch.PatchMethod, PatchKind.Prefix, issues);
        foreach (var patch in patches.Postfixes) CheckPatch(context, patch.PatchMethod, PatchKind.Postfix, issues);
        foreach (var patch in patches.Finalizers) CheckPatch(context, patch.PatchMethod, PatchKind.Finalizer, issues);
        return issues;
    }

    private static void CheckPatch(Context context, MethodInfo patch, PatchKind kind, List<CompatIssue> issues)
    {
        var parameters = patch.GetParameters();
        var first = 0;

        if (kind == PatchKind.Postfix && patch.ReturnType != typeof(void) && parameters.Length > 0 && parameters[0].ParameterType == patch.ReturnType)
        {
            // Harmony 3 checks each passthrough against the previous passthrough's result type.
            // We approximate the chain with the original's return type, which every link must be compatible with.
            first = 1;
            // Harmony 3 stops at the first error, so report only one of the two
            if (V3Binding.ValidateReturnBinding(context.ReturnType, parameters[0].ParameterType) is { } inReason)
                issues.Add(Binding(context, patch, inReason, $"Passthrough parameter '{parameters[0].Name}'", "return type", context.ReturnType, parameters[0].ParameterType));
            else if (V3Binding.ValidateReturnBinding(patch.ReturnType, context.ReturnType) is { } outReason)
                issues.Add(Binding(context, patch, outReason, "Passthrough return value", "target return type", context.ReturnType, patch.ReturnType));
        }

        if (kind == PatchKind.Finalizer && patch.ReturnType != typeof(void))
        {
            if (V3Binding.ValidateReturnBinding(patch.ReturnType, typeof(Exception)) is not null)
                issues.Add(new CompatIssue(CompatRuleIds.ParameterBinding, CompatSeverity.WillFail,
                    $"Finalizer returns {V3CompatFormatting.FormatType(patch.ReturnType)}, but must return void or Exception.",
                    patch, context.Original));
        }

        for (var i = first; i < parameters.Length; i++)
            CheckParameter(context, patch, parameters[i], issues);
    }

    private static void CheckParameter(Context context, MethodInfo patch, ParameterInfo parameter, List<CompatIssue> issues)
    {
        var argument = GetArgumentAttributes(parameter.GetCustomAttributes(true)).FirstOrDefault();
        // ArgumentMode.Original (and the Infix-only modes) are rare in Harmony 2 mods; their rules didn't change for ordinary patches.
        if (argument is not null && HarmonyArgumentMode?.GetValue(argument, null) is Enum mode && Convert.ToInt32(mode) != 0)
            return;

        var parameterType = parameter.ParameterType;
        var realName = argument is not null
            ? argument.OriginalName ?? parameter.Name ?? string.Empty
            : GetRealName(GetBaseArguments(patch), parameter.Name, null) ?? parameter.Name ?? string.Empty;

        switch (realName)
        {
            case "__instance":
            {
                var boxes = context.ReceiverType.IsValueType && V3Binding.ElementType(parameterType) == typeof(object);
                if (V3Binding.ValidateBinding(context.ReceiverStorage, parameterType, boxes) is { } reason)
                {
                    issues.Add(context.ReceiverStorage is null
                        ? new CompatIssue(CompatRuleIds.ParameterBinding, CompatSeverity.WillFail,
                            $"Parameter '{parameter.Name}' cannot be '{V3CompatFormatting.FormatType(parameterType)}' on a static method (no instance exists).",
                            patch, context.Original)
                        : Binding(context, patch, reason, $"Parameter '{parameter.Name}'", "target instance", context.ReceiverStorage, parameterType));
                }
                return;
            }
            case "__originalMethod":
            {
                var source = context.Original is MethodInfo ? typeof(MethodInfo) : typeof(ConstructorInfo);
                if (V3Binding.ValidateBinding(source, parameterType, valueOnly: true) is { } reason)
                    issues.Add(ReadOnlyBinding(context, patch, reason, parameter.Name, "__originalMethod", source, parameterType));
                return;
            }
            case "__exception":
            {
                if (V3Binding.ValidateBinding(typeof(Exception), parameterType, valueOnly: true) is { } reason)
                    issues.Add(ReadOnlyBinding(context, patch, reason, parameter.Name, "__exception", typeof(Exception), parameterType));
                return;
            }
            case "__runOriginal":
            {
                if (V3Binding.ValidateBinding(typeof(bool), parameterType, valueOnly: true) is { } reason)
                    issues.Add(ReadOnlyBinding(context, patch, reason, parameter.Name, "__runOriginal", typeof(bool), parameterType));
                return;
            }
            case "__args":
            {
                if (V3Binding.ValidateBinding(typeof(object[]), parameterType, valueOnly: true) is { } reason)
                    issues.Add(ReadOnlyBinding(context, patch, reason, parameter.Name, "__args", typeof(object[]), parameterType));
                foreach (var originalParameter in context.Parameters)
                {
                    if (V3Binding.CanStoreInObjectArray(V3Binding.ElementType(originalParameter.ParameterType))) continue;
                    issues.Add(new CompatIssue(CompatRuleIds.ArgsArrayUnrepresentable, CompatSeverity.WillFail,
                        $"Parameter '__args' cannot be used because argument '{originalParameter.Name}' ({V3CompatFormatting.FormatType(originalParameter.ParameterType)}) cannot be stored in object[].",
                        patch, context.Original));
                }
                return;
            }
            case "__result":
            {
                // Harmony 2 already refuses __result on void methods and non-assignable __result types.
                if (context.ReturnType == typeof(void)) return;
                var boxes = V3Binding.ElementType(parameterType) == typeof(object);
                if (V3Binding.ValidateBinding(context.ReturnType, parameterType, boxes) is { } reason)
                    issues.Add(Binding(context, patch, reason, $"Parameter '{parameter.Name}'", "return type", context.ReturnType, parameterType));
                return;
            }
            // Same rules as Harmony 2, or not available to ordinary patches
            case "__resultRef":
            case "__state":
            case "__originalMember":
                return;
        }

        if (realName.StartsWith("___", StringComparison.Ordinal))
        {
            CheckField(context, patch, parameter, realName.Substring(3), issues);
            return;
        }

        // __0, __1, ... and malformed indices are validated the same way by Harmony 2
        if (realName.StartsWith("__", StringComparison.Ordinal))
        {
            if (!int.TryParse(realName.Substring(2), out var index) || index < 0 || index >= context.Parameters.Length) return;
            CheckArgument(context, patch, parameter, index, issues);
            return;
        }

        var argumentIndex = GetArgumentIndex(patch, context.ParameterNames, parameter);
        // -1 means a delegate injection or an unknown name. Harmony 2 already refuses unknown names.
        if (argumentIndex >= 0)
            CheckArgument(context, patch, parameter, argumentIndex, issues);
    }

    private static void CheckArgument(Context context, MethodInfo patch, ParameterInfo parameter, int index, List<CompatIssue> issues)
    {
        var source = context.Parameters[index].ParameterType;
        var requested = parameter.ParameterType;
        var originalName = context.ParameterNames[index];
        var label = string.Equals(parameter.Name, originalName, StringComparison.Ordinal) || string.IsNullOrEmpty(originalName)
            ? $"Parameter '{parameter.Name}' (argument {index})"
            : $"Parameter '{parameter.Name}' (argument {index}, '{originalName}')";

        if (V3Binding.ValidateBinding(source, requested, boxes: true) is { } reason)
            issues.Add(Binding(context, patch, reason, label, "target passes", source, requested, verb: string.Empty));

        if (requested == typeof(object).MakeByRefType() && !parameter.IsOut && !source.IsByRef && source.IsValueType)
        {
            var typeName = V3CompatFormatting.FormatType(source);
            issues.Add(new CompatIssue(CompatRuleIds.RefObjectWriteBack, CompatSeverity.BehaviorChange,
                $"{label} uses 'ref object' for a by-value {typeName} argument. Harmony 3 writes assignments back (assigned value must be exact type {typeName} or it throws InvalidCastException).",
                patch, context.Original));
        }
    }

    private static void CheckField(Context context, MethodInfo patch, ParameterInfo parameter, string name, List<CompatIssue> issues)
    {
        var field = name.Length != 0 && name.All(char.IsDigit)
            ? AccessTools.DeclaredField(context.ReceiverType, int.Parse(name))
            : AccessTools.Field(context.ReceiverType, name);
        // Harmony 2 already refuses unknown fields
        if (field is null) return;

        var ownerName = V3CompatFormatting.FormatType(field.DeclaringType);
        var fieldLabel = $"Field '{parameter.Name}' ({ownerName}.{field.Name})";

        if (!field.IsStatic && context.Original.IsStatic && !HasSurrogateReceiver(context, field.DeclaringType!))
        {
            var firstArg = context.Parameters.Length > 0
                ? $"the first argument is {V3CompatFormatting.FormatType(context.Parameters[0].ParameterType)} instead of {ownerName}"
                : $"the method has no {ownerName} argument";
            issues.Add(new CompatIssue(CompatRuleIds.FieldWithoutReceiver, CompatSeverity.WillFail,
                $"{fieldLabel} is an instance field on a static method, and {firstArg}.",
                patch, context.Original));
            return;
        }

        if (V3Binding.ValidateBinding(field.FieldType, parameter.ParameterType) is { } reason)
            issues.Add(Binding(context, patch, reason, fieldLabel, "field type", field.FieldType, parameter.ParameterType));
    }

    /// <summary>MethodCreatorTools.SurrogateReceiver</summary>
    private static bool HasSurrogateReceiver(Context context, Type declaringType)
    {
        if (context.Parameters.Length == 0) return false;
        var type = V3Binding.ElementType(context.Parameters[0].ParameterType);
        return type.IsValueType || declaringType.IsValueType
            ? type == declaringType
            : V3Binding.BindingIncompatibility(type, declaringType) is null;
    }

    private static CompatIssue Binding(Context context, MethodInfo patch, string reason, string subject, string sourceLabel, Type? source, Type requested, string verb = " is") => new(
        CompatRuleIds.ParameterBinding, CompatSeverity.WillFail,
        $"{subject} is {V3CompatFormatting.FormatType(requested)}, but {sourceLabel}{verb} {V3CompatFormatting.FormatType(source)} ({reason}).",
        patch, context.Original);

    private static CompatIssue ReadOnlyBinding(Context context, MethodInfo patch, string reason, string? paramName, string specialName, Type source, Type requested) => new(
        CompatRuleIds.ParameterBinding, CompatSeverity.WillFail,
        requested.IsByRef
            ? $"Parameter '{paramName}' cannot use 'ref' (got {V3CompatFormatting.FormatType(requested)}, but {specialName} is read-only)."
            : $"Parameter '{paramName}' is {V3CompatFormatting.FormatType(requested)}, but {specialName} provides {V3CompatFormatting.FormatType(source)} ({reason}).",
        patch, context.Original);

    // Argument name resolution, as in Harmony's PatchArgumentExtensions (unchanged between 2.4.3 and 3.0.0-rc.9)

    private static IEnumerable<HarmonyArgument> GetArgumentAttributes(object[] attributes) => attributes.OfType<HarmonyArgument>();

    private static IEnumerable<HarmonyArgument> GetBaseArguments(MethodInfo patch)
    {
        var arguments = GetArgumentAttributes(patch.GetCustomAttributes(true));
        return patch.DeclaringType is { } type ? arguments.Union(GetArgumentAttributes(type.GetCustomAttributes(true))) : arguments;
    }

    private static string? GetRealName(IEnumerable<HarmonyArgument> attributes, string? name, string[]? originalParameterNames)
    {
        var attribute = attributes.FirstOrDefault(x => x.OriginalName == name);
        if (attribute is null) return null;
        if (!string.IsNullOrEmpty(attribute.NewName)) return attribute.NewName;
        if (originalParameterNames is not null && attribute.Index >= 0 && attribute.Index < originalParameterNames.Length) return originalParameterNames[attribute.Index];
        return null;
    }

    private static int GetArgumentIndex(MethodInfo patch, string[] originalParameterNames, ParameterInfo patchParameter)
    {
        var attribute = GetArgumentAttributes(patchParameter.GetCustomAttributes(true)).FirstOrDefault();
        if (attribute is not null)
        {
            if (!string.IsNullOrEmpty(attribute.OriginalName))
                return Array.IndexOf(originalParameterNames, attribute.OriginalName);
            if (attribute.Index >= 0 && attribute.Index < originalParameterNames.Length)
                return attribute.Index;
        }

        var name = GetRealName(GetArgumentAttributes(patch.GetCustomAttributes(true)), patchParameter.Name, originalParameterNames)
                   ?? (patch.DeclaringType is { } type ? GetRealName(GetArgumentAttributes(type.GetCustomAttributes(true)), patchParameter.Name, originalParameterNames) : null)
                   ?? patchParameter.Name;
        return Array.IndexOf(originalParameterNames, name);
    }
}
