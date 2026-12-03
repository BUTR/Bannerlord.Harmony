using System;
using System.Reflection;

namespace Bannerlord.Harmony.V3Compat;

/// <summary>How a mod is affected when Bannerlord.Harmony moves to Harmony 3.</summary>
public enum CompatSeverity
{
    /// <summary>Harmony 3 refuses the patch. Patching throws, which usually aborts the rest of the mod's PatchAll.</summary>
    WillFail = 0,
    /// <summary>The patch is applied, but runs differently than on Harmony 2.</summary>
    BehaviorChange = 1,
    /// <summary>Worth knowing, unlikely to matter.</summary>
    Info = 2,
}

/// <summary>
/// Stable identifiers, kept the same across the switch to Harmony 3 so the guide's links keep working.
/// Every mod is checked the same way: Harmony 3 keeps the Harmony 2 API, so the Harmony version a mod is built
/// against says nothing about whether it works. Only its patches do.
/// </summary>
public static class CompatRuleIds
{
    /// <summary>The fix guide for mod authors, docs/harmony-3-compatibility.md. Each rule has an anchor named after its lower-case ID.</summary>
    public const string GuideUrl = "https://github.com/BUTR/Bannerlord.Harmony/blob/dev/docs/harmony-3-compatibility.md";

    public static string GuideUrlFor(string ruleId) => $"{GuideUrl}#{ruleId.ToLowerInvariant()}";

    /// <summary>A prefix/postfix/finalizer parameter has a type that Harmony 3 refuses to bind.</summary>
    public const string ParameterBinding = "HV3-B001";
    /// <summary>__args is used on a method with an argument that cannot be boxed into object[].</summary>
    public const string ArgsArrayUnrepresentable = "HV3-B002";
    /// <summary>A ___field injection on a static method has no compatible receiver.</summary>
    public const string FieldWithoutReceiver = "HV3-B003";
    /// <summary>A ref object parameter bound to a by-value value-type argument now writes back.</summary>
    public const string RefObjectWriteBack = "HV3-C001";
    /// <summary>AccessTools.IsNetCoreRuntime / IsNetFrameworkRuntime return a different value on this runtime.</summary>
    public const string RuntimeDetection = "HV3-C002";
}

/// <summary>A raw problem found by a rule, before the owning module is resolved.</summary>
internal sealed record CompatIssue(
    string RuleId,
    CompatSeverity Severity,
    string Message,
    MethodInfo? PatchMethod = null,
    MethodBase? Target = null,
    Assembly? Assembly = null);

/// <summary>A problem attributed to a mod.</summary>
/// <param name="ModuleId">The module that contains the patch method (or, for assembly rules, the assembly). Falls back to <paramref name="PatchedFrom"/>.</param>
/// <param name="PatchedFrom">The module whose code called Harmony to apply the patch, when the patch was seen as it was applied.</param>
/// <param name="BuiltAgainstHarmony">The 0Harmony version the assembly references. Information only: Harmony 2 and 3 share the API, so it doesn't affect the result.</param>
public sealed record CompatFinding(
    string RuleId,
    CompatSeverity Severity,
    string ModuleId,
    string ModuleName,
    string? HarmonyId,
    string? PatchedFrom,
    string? PatchMethod,
    string? TargetMethod,
    string AssemblyName,
    Version? BuiltAgainstHarmony,
    string Message);
