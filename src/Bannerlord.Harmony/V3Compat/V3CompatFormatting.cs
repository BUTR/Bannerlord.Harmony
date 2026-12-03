using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Bannerlord.Harmony.V3Compat;

/// <summary>Human-readable C# formatting for types, methods, and severities used in compatibility findings and reports.</summary>
internal static class V3CompatFormatting
{
    private static readonly Dictionary<Type, string> Aliases = new()
    {
        [typeof(void)] = "void",
        [typeof(bool)] = "bool",
        [typeof(byte)] = "byte",
        [typeof(sbyte)] = "sbyte",
        [typeof(short)] = "short",
        [typeof(ushort)] = "ushort",
        [typeof(int)] = "int",
        [typeof(uint)] = "uint",
        [typeof(long)] = "long",
        [typeof(ulong)] = "ulong",
        [typeof(float)] = "float",
        [typeof(double)] = "double",
        [typeof(decimal)] = "decimal",
        [typeof(char)] = "char",
        [typeof(string)] = "string",
        [typeof(object)] = "object",
    };

    public static string FormatCounts(int willFail, int behaviorChange, int info, bool includeZeros)
    {
        var parts = new List<string>(3);
        if (includeZeros || willFail > 0) parts.Add($"{willFail} will fail");
        if (includeZeros || behaviorChange > 0) parts.Add($"{behaviorChange} {(behaviorChange == 1 ? "behavior change" : "behavior changes")}");
        if (includeZeros || info > 0) parts.Add($"{info} info");
        return string.Join(", ", parts);
    }

    public static string FormatSeverity(CompatSeverity severity) => severity switch
    {
        CompatSeverity.WillFail => "WILL FAIL",
        CompatSeverity.BehaviorChange => "BEHAVIOR CHANGE",
        CompatSeverity.Info => "INFO",
        _ => severity.ToString().ToUpperInvariant(),
    };

    public static string FormatType(Type? type)
    {
        if (type is null) return "nothing";
        if (type.IsByRef) return $"ref {FormatType(type.GetElementType())}";
        if (type.IsPointer) return $"{FormatType(type.GetElementType())}*";
        if (type.IsArray)
        {
            var rank = type.GetArrayRank();
            var brackets = rank == 1 ? "[]" : $"[{new string(',', rank - 1)}]";
            return $"{FormatType(type.GetElementType())}{brackets}";
        }
        if (Aliases.TryGetValue(type, out var alias)) return alias;
        if (Nullable.GetUnderlyingType(type) is { } underlying) return $"{FormatType(underlying)}?";

        var name = type.Name;
        if (type.IsGenericType)
        {
            var tick = name.IndexOf('`');
            if (tick >= 0) name = name.Substring(0, tick);
            var args = string.Join(", ", type.GetGenericArguments().Select(FormatType));
            name = $"{name}<{args}>";
        }

        if (type.IsNested && !type.IsGenericParameter && type.DeclaringType is { } declaring)
            return $"{FormatType(declaring)}.{name}";

        return name;
    }

    public static string FormatMethod(MethodBase method)
    {
        var prefix = method.IsStatic ? "static " : string.Empty;
        var returnType = method is MethodInfo mi ? $"{FormatType(mi.ReturnType)} " : string.Empty;
        var declaring = method.DeclaringType?.FullName?.Replace('+', '.') ?? "<global>";
        var parameters = string.Join(", ", method.GetParameters().Select(FormatParameter));
        return $"{prefix}{returnType}{declaring}.{method.Name}({parameters})";
    }

    private static string FormatParameter(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        string formattedType;
        if (type.IsByRef)
        {
            var modifier = parameter.IsOut ? "out" : parameter.IsIn ? "in" : "ref";
            formattedType = $"{modifier} {FormatType(type.GetElementType())}";
        }
        else
        {
            formattedType = FormatType(type);
        }

        return string.IsNullOrEmpty(parameter.Name) ? formattedType : $"{formattedType} {parameter.Name}";
    }
}
