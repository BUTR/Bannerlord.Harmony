using HarmonyLib;

using System;
using System.Reflection;
using System.Runtime.CompilerServices;

#pragma warning disable IDE0060 // Unused parameters: the patches only exist for their signatures

namespace Bannerlord.Harmony.V3CompatTest;

// Every patch targets these methods, not game methods, and every patch body is empty:
// the wrong bindings are never dereferenced, so the module is safe to load.

public class Animal { }
public class Rock { }
public interface IThing { }
public sealed class SealedThing { }

public class Targets
{
    public int count = 1;

    [MethodImpl(MethodImplOptions.NoInlining)] public int Instance(Animal a, int x) => x + count;
    [MethodImpl(MethodImplOptions.NoInlining)] public static int Static(int x) => x;
    [MethodImpl(MethodImplOptions.NoInlining)] public static int StaticWithAnimal(Animal a) => 1;
    [MethodImpl(MethodImplOptions.NoInlining)] public Animal WithInterface(IThing t, SealedThing s) => new();
    [MethodImpl(MethodImplOptions.NoInlining)] public void WithRef(ref Animal a) { }
    [MethodImpl(MethodImplOptions.NoInlining)] public int Late(Animal a) => 0;
}

/// <summary>One patch per case. Expected rule in the name; "Good" must not be reported.</summary>
public static class Cases
{
    public static readonly (string Name, string Expected, MethodBase Target, MethodInfo Patch, HarmonyPatchType Kind)[] Early =
    [
        ("Good_Prefix", "none", T(nameof(Targets.Instance)), P(typeof(Good_Prefix)), HarmonyPatchType.Prefix),
        ("Instance_UnrelatedClass", "HV3-B001", T(nameof(Targets.Instance)), P(typeof(Instance_UnrelatedClass)), HarmonyPatchType.Prefix),
        ("Instance_RefOnStatic", "HV3-B001", T(nameof(Targets.Static)), P(typeof(Instance_RefOnStatic)), HarmonyPatchType.Prefix),
        ("Arg_UnrelatedClass", "HV3-B001", T(nameof(Targets.Instance)), P(typeof(Arg_UnrelatedClass)), HarmonyPatchType.Prefix),
        ("Arg_IntAsString", "HV3-B001", T(nameof(Targets.Instance)), P(typeof(Arg_IntAsString)), HarmonyPatchType.Prefix),
        ("Arg_ByIndex_UnrelatedClass", "HV3-B001", T(nameof(Targets.Instance)), P(typeof(Arg_ByIndex_UnrelatedClass)), HarmonyPatchType.Prefix),
        ("Arg_Renamed_UnrelatedClass", "HV3-B001", T(nameof(Targets.Instance)), P(typeof(Arg_Renamed_UnrelatedClass)), HarmonyPatchType.Prefix),
        ("Arg_InterfaceAsSealedClass", "HV3-B001", T(nameof(Targets.WithInterface)), P(typeof(Arg_InterfaceAsSealedClass)), HarmonyPatchType.Prefix),
        ("Arg_SealedClassAsInterface", "HV3-B001", T(nameof(Targets.WithInterface)), P(typeof(Arg_SealedClassAsInterface)), HarmonyPatchType.Prefix),
        ("Arg_RefUnrelatedClass", "HV3-B001", T(nameof(Targets.WithRef)), P(typeof(Arg_RefUnrelatedClass)), HarmonyPatchType.Prefix),
        ("OriginalMethod_ByRef", "HV3-B001", T(nameof(Targets.Instance)), P(typeof(OriginalMethod_ByRef)), HarmonyPatchType.Prefix),
        ("Args_ByRef", "HV3-B001", T(nameof(Targets.Instance)), P(typeof(Args_ByRef)), HarmonyPatchType.Prefix),
        ("Exception_ByRef", "HV3-B001", T(nameof(Targets.Instance)), P(typeof(Exception_ByRef)), HarmonyPatchType.Finalizer),
        ("Finalizer_ReturnsBool", "HV3-B001", T(nameof(Targets.Instance)), P(typeof(Finalizer_ReturnsBool)), HarmonyPatchType.Finalizer),
        ("Field_OnStaticWithoutReceiver", "HV3-B003", T(nameof(Targets.StaticWithAnimal)), P(typeof(Field_OnStaticWithoutReceiver)), HarmonyPatchType.Prefix),
        ("Arg_RefObjectOnInt", "HV3-C001", T(nameof(Targets.Instance)), P(typeof(Arg_RefObjectOnInt)), HarmonyPatchType.Prefix),
    ];

    /// <summary>Applied when a game starts, to check that late patches are reported too.</summary>
    public static readonly (string Name, string Expected, MethodBase Target, MethodInfo Patch, HarmonyPatchType Kind)[] Late =
    [
        ("Late_UnrelatedClass", "HV3-B001", T(nameof(Targets.Late)), P(typeof(Late_UnrelatedClass)), HarmonyPatchType.Prefix),
    ];

    private static MethodBase T(string name) => AccessTools.Method(typeof(Targets), name);
    private static MethodInfo P(Type type) => AccessTools.FirstMethod(type, x => x.Name is "Prefix" or "Postfix" or "Finalizer");
}

public static class Good_Prefix { public static void Prefix(Targets __instance, Animal a, int x, int ___count, object[] __args, MethodBase __originalMethod) { } }

// HV3-B001
public static class Instance_UnrelatedClass { public static void Prefix(Rock __instance) { } }
public static class Instance_RefOnStatic { public static void Prefix(ref Targets __instance) { } }
public static class Arg_UnrelatedClass { public static void Prefix(Rock a) { } }
public static class Arg_IntAsString { public static void Prefix(string x) { } }
public static class Arg_ByIndex_UnrelatedClass { public static void Prefix(Rock __0) { } }
public static class Arg_Renamed_UnrelatedClass { public static void Prefix([HarmonyArgument("a")] Rock renamed) { } }
public static class Arg_InterfaceAsSealedClass { public static void Prefix(SealedThing t) { } }
public static class Arg_SealedClassAsInterface { public static void Prefix(IThing s) { } }
public static class Arg_RefUnrelatedClass { public static void Prefix(ref Rock a) { } }
public static class OriginalMethod_ByRef { public static void Prefix(ref MethodBase __originalMethod) { } }
public static class Args_ByRef { public static void Prefix(ref object[] __args) { } }
public static class Exception_ByRef { public static void Finalizer(ref Exception __exception) { } }
// Returning false stores a null exception: the target never throws, so nothing is swallowed
public static class Finalizer_ReturnsBool { public static bool Finalizer() => false; }

// HV3-B003: instance field ___count on a static method whose first argument isn't a Targets
public static class Field_OnStaticWithoutReceiver { public static void Prefix(int ___count) { } }

// HV3-C001: Harmony 3 writes 'ref object' back into the by-value int argument
public static class Arg_RefObjectOnInt { public static void Prefix(ref object x) { } }

public static class Late_UnrelatedClass { public static void Prefix(Rock a) { } }

/// <summary>HV3-C002: only reported on the Xbox / Game Pass (.NET) build, where this value changes in Harmony 3.</summary>
public static class RuntimeCheck
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool IsNetCore() => AccessTools.IsNetCoreRuntime;
}
