using HarmonyLib;

using System;
using System.Collections.Generic;
using System.Reflection;

namespace Bannerlord.Harmony.V3Compat.Rules;

/// <summary>The patches of one original method, from either <see cref="Patches"/> or <see cref="PatchInfo"/>.</summary>
internal sealed record PatchSet(IReadOnlyList<Patch> Prefixes, IReadOnlyList<Patch> Postfixes, IReadOnlyList<Patch> Transpilers, IReadOnlyList<Patch> Finalizers)
{
    public static PatchSet From(Patches patches) => new(patches.Prefixes, patches.Postfixes, patches.Transpilers, patches.Finalizers);
    public static PatchSet From(PatchInfo patchInfo) => new(patchInfo.prefixes, patchInfo.postfixes, patchInfo.transpilers, patchInfo.finalizers);

    public IEnumerable<Patch> All()
    {
        foreach (var patch in Prefixes) yield return patch;
        foreach (var patch in Postfixes) yield return patch;
        foreach (var patch in Transpilers) yield return patch;
        foreach (var patch in Finalizers) yield return patch;
    }

    public PatchSet Where(Func<Patch, bool> predicate) => new(
        [.. System.Linq.Enumerable.Where(Prefixes, predicate)],
        [.. System.Linq.Enumerable.Where(Postfixes, predicate)],
        [.. System.Linq.Enumerable.Where(Transpilers, predicate)],
        [.. System.Linq.Enumerable.Where(Finalizers, predicate)]);
}

/// <summary>A rule that checks the patches applied to one original method.</summary>
internal interface IPatchedMethodRule
{
    IEnumerable<CompatIssue> Check(MethodBase original, PatchSet patches);
}

/// <summary>A rule that checks a mod assembly that references Harmony.</summary>
internal interface IAssemblyRule
{
    /// <summary>False when the rule cannot report anything in this process, so assemblies don't need to be scanned.</summary>
    bool IsApplicable { get; }

    IEnumerable<CompatIssue> Check(Assembly assembly);
}
