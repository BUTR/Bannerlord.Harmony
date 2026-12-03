using System;
using System.Linq;
using System.Reflection;

namespace Bannerlord.Harmony.V3Compat;

/// <summary>
/// Port of Harmony 3.0.0-rc.9's binding compatibility checks (Harmony/Internal/MethodCreatorTools.cs).
/// Keep in sync with Harmony 3 until it is final: these decide whether v3 rejects a patch parameter.
/// Only the ordinary-patch paths are ported. Infix, generic family builds and MethodBodyPatching are left out,
/// because Harmony 2 mods cannot use them.
/// </summary>
internal static class V3Binding
{
    private static readonly PropertyInfo? IsFunctionPointerProperty = typeof(Type).GetProperty("IsFunctionPointer");

    public static Type ElementType(Type type) => type.IsByRef ? type.GetElementType()! : type;

    public static bool IsNativePointer(Type type) => type.IsPointer || IsFunctionPointerProperty?.GetValue(type, null) is true;

    /// <summary>MethodCreatorTools.CanStoreInObjectArray</summary>
    public static bool CanStoreInObjectArray(Type type)
    {
        if (IsNativePointer(type) || type.IsByRef || type.IsGenericParameter && ((int) type.GenericParameterAttributes & 0x20) != 0
            || type == typeof(TypedReference) || type == typeof(ArgIterator) || type == typeof(RuntimeArgumentHandle))
            return false;
        return !type.GetCustomAttributes(false).Any(attribute => attribute.GetType().FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute");
    }

    /// <summary>MethodCreatorTools.BindingIncompatibility, with definitionWide = false and uncheckedReferenceBinding = false.</summary>
    /// <returns>The reason Harmony 3 refuses the binding, or null if it accepts it.</returns>
    public static string? BindingIncompatibility(Type source, Type destination, bool boxes = false)
    {
        source = ElementType(source);
        destination = ElementType(destination);
        if (source == destination) return null;
        if (source.ContainsGenericParameters || destination.ContainsGenericParameters) return null;
        if (IsNativePointer(source) || IsNativePointer(destination)) return null;
        if (source.IsValueType != destination.IsValueType)
        {
            if (source.IsValueType && boxes)
                return destination.IsAssignableFrom(Nullable.GetUnderlyingType(source) ?? source)
                    ? null
                    : $"a boxed {V3CompatFormatting.FormatType(source)} cannot be cast to {V3CompatFormatting.FormatType(destination)}";
            return "value types are not boxed here";
        }
        if (source.IsValueType) return null;
        if (source.IsAssignableFrom(destination) || destination.IsAssignableFrom(source)) return null;
        if (source.IsCOMObject || destination.IsCOMObject || source.IsImport || destination.IsImport
            || typeof(MarshalByRefObject).IsAssignableFrom(source) || typeof(MarshalByRefObject).IsAssignableFrom(destination)) return null;
        if (source.IsArray && (destination.IsArray || destination.IsInterface)
            || destination.IsArray && source.IsInterface) return null;
        if (source.IsGenericType && destination.IsGenericType
            && typeof(Delegate).IsAssignableFrom(source) && typeof(Delegate).IsAssignableFrom(destination)) return null;
        if (source.IsInterface && destination.IsInterface) return null;
        if (source.IsInterface || destination.IsInterface)
            return (source.IsInterface ? destination : source).IsSealed ? "sealed class does not implement interface" : null;
        return "unrelated classes";
    }

    /// <summary>The reason part of MethodCreatorTools.ValidateBinding.</summary>
    public static string? ValidateBinding(Type? source, Type requested, bool boxes = false, bool valueOnly = false)
    {
        if (valueOnly && requested.IsByRef)
            return "read-only parameter cannot use 'ref'";
        if (source is null)
            return requested.IsByRef || requested.IsValueType || IsNativePointer(requested) ? "no instance exists on a static method" : null;
        return BindingIncompatibility(source, requested, boxes);
    }

    /// <summary>The reason part of MethodCreatorTools.ValidateReturnBinding.</summary>
    public static string? ValidateReturnBinding(Type source, Type destination)
    {
        if (source == typeof(void) || destination == typeof(void))
            return "cannot pass through void";
        if (source.IsByRef != destination.IsByRef)
            return "ref/value mismatch on return value";
        return BindingIncompatibility(source, destination);
    }
}
