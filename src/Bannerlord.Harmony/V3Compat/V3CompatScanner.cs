using Bannerlord.BUTR.Shared.Helpers;
using Bannerlord.Harmony.V3Compat.Rules;

using HarmonyLib;
using HarmonyLib.BUTR.Extensions;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Bannerlord.Harmony.V3Compat;

/// <summary>
/// Finds mods that would not work, or would work differently, once Bannerlord.Harmony ships Harmony 3.
/// </summary>
/// <remarks>
/// Every patch and unpatch in Harmony goes through PatchFunctions.UpdateWrapper(MethodBase, PatchInfo),
/// in 2.4.3 as in 3.0. A postfix on it checks each patch as soon as it is successfully applied, and notes which
/// module called Harmony. Patches applied before the hook was installed are picked up by a one-time sweep.
/// The postfix runs inside Harmony's patch lock, so it only runs the cheap rules and queues what it finds;
/// module lookup and reporting happen later, on the main thread, in <see cref="Flush"/>.
/// <para>
/// Harmony 3 also validates transpiled IL (stack depth, branches to unmarked labels). Not checked here:
/// Harmony 2.4.3 already refuses such transpilers at patch time on both .NET Framework and .NET
/// (ILGenerator rejects unmarked labels, and the replacement is JIT-compiled while patching).
/// </para>
/// </remarks>
public sealed class V3CompatScanner
{
    private const string HarmonyId = "Bannerlord.Harmony.V3Compat";
    private const string UnknownModule = "NOT WITHIN A MODULE";

    private static V3CompatScanner? _instance;

    private readonly object _sync = new();
    private readonly IPatchedMethodRule[] _patchRules = [new PatchBindingRule()];
    private readonly IAssemblyRule[] _assemblyRules = [new RuntimeDetectionRule()];

    private readonly HashSet<(MethodBase Original, MethodInfo Patch)> _checkedPatches = [];
    private readonly HashSet<Assembly> _scannedAssemblies = [];
    private readonly List<(CompatIssue Issue, string? HarmonyId, Assembly? Caller)> _pending = [];
    private readonly HashSet<string> _findingKeys = [];
    private readonly List<CompatFinding> _findings = [];
    private readonly List<string> _log = [];

    /// <summary>Findings resolved by the last <see cref="Flush"/>.</summary>
    public IReadOnlyList<CompatFinding> Findings => _findings;

    /// <summary>Notes about the scanner itself: hook state, rules that failed.</summary>
    public IReadOnlyList<string> Log => _log;

    /// <summary>True if patches are checked as they are applied, false if only by sweeping.</summary>
    public bool IsHooked { get; private set; }

    /// <summary>True when issues were found since the last <see cref="Flush"/>.</summary>
    public bool HasPending
    {
        get { lock (_sync) return _pending.Count > 0; }
    }

    /// <summary>
    /// Hooks Harmony and checks the patches that already exist. Call as early as possible:
    /// Bannerlord.Harmony is first in the load order, so this is before any other mod's OnSubModuleLoad.
    /// </summary>
    public void Install()
    {
        _instance = this;

        var updateWrapper = AccessTools2.Method("HarmonyLib.PatchFunctions:UpdateWrapper", [typeof(MethodBase), typeof(PatchInfo)], logErrorInTrace: false);
        if (updateWrapper is not null)
        {
            try
            {
                new HarmonyLib.Harmony(HarmonyId).Patch(updateWrapper, postfix: new HarmonyMethod(typeof(V3CompatScanner), nameof(UpdateWrapperPostfix)));
                IsHooked = true;
            }
            catch (Exception e)
            {
                lock (_sync) _log.Add($"Could not hook Harmony, falling back to sweeping: {e.GetType().Name}: {e.Message}");
            }
        }
        else
        {
            lock (_sync) _log.Add("PatchFunctions.UpdateWrapper(MethodBase, PatchInfo) not found, falling back to sweeping");
        }

        Sweep();
    }

    /// <summary>Checks every patched method for patches not seen yet. Needed only before the hook exists, or without it.</summary>
    public void Sweep()
    {
        foreach (var original in HarmonyLib.Harmony.GetAllPatchedMethods().ToList())
        {
            if (original is not null && HarmonyLib.Harmony.GetPatchInfo(original) is { } patches)
                CheckPatches(original, PatchSet.From(patches), caller: null);
        }
    }

    /// <summary>Checks mod assemblies that weren't checked yet. Call once the mods are loaded, e.g. at the main menu.</summary>
    public void ScanAssemblies()
    {
        var rules = _assemblyRules.Where(x => x.IsApplicable).ToArray();
        if (rules.Length == 0) return;

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            lock (_sync)
            {
                if (!_scannedAssemblies.Add(assembly)) continue;
            }
            if (!IsModAssemblyUsingHarmony(assembly)) continue;

            foreach (var rule in rules)
            {
                try
                {
                    var issues = rule.Check(assembly).ToList();
                    lock (_sync) _pending.AddRange(issues.Select(x => (x, (string?) null, (Assembly?) null)));
                }
                catch (Exception e)
                {
                    lock (_sync) _log.Add($"{rule.GetType().Name} failed on {assembly.FullName}: {e}");
                }
            }
        }
    }

    /// <summary>Attributes queued issues to modules and adds them to <see cref="Findings"/>. Call on the main thread, once modules are loaded.</summary>
    /// <returns>The number of new findings.</returns>
    public int Flush()
    {
        List<(CompatIssue Issue, string? HarmonyId, Assembly? Caller)> pending;
        lock (_sync)
        {
            pending = [.. _pending];
            _pending.Clear();
        }

        var before = _findings.Count;
        foreach (var (issue, harmonyId, caller) in pending)
            AddFinding(issue, harmonyId, caller);
        return _findings.Count - before;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void UpdateWrapperPostfix(MethodBase original, PatchInfo patchInfo)
    {
        // Never let a scanner bug break another mod's patching
        try
        {
            _instance?.CheckPatches(original, PatchSet.From(patchInfo), caller: FindCaller);
        }
        catch (Exception e)
        {
            if (_instance is { } instance)
                lock (instance._sync) instance._log.Add($"Check of {original?.FullDescription()} failed: {e}");
        }
    }

    private void CheckPatches(MethodBase original, PatchSet patches, Func<Assembly?>? caller)
    {
        PatchSet fresh;
        lock (_sync)
        {
            fresh = patches.Where(x => x.PatchMethod.DeclaringType?.Assembly != typeof(V3CompatScanner).Assembly && _checkedPatches.Add((original, x.PatchMethod)));
        }
        if (!fresh.All().Any()) return;

        List<CompatIssue> issues = [];
        foreach (var rule in _patchRules)
        {
            try
            {
                issues.AddRange(rule.Check(original, fresh));
            }
            catch (Exception e)
            {
                lock (_sync) _log.Add($"{rule.GetType().Name} failed on {original.FullDescription()}: {e}");
            }
        }
        if (issues.Count == 0) return;

        // Walking the stack costs, so only when there is something to report
        var callerAssembly = caller?.Invoke();
        lock (_sync)
        {
            foreach (var issue in issues)
                _pending.Add((issue, FindOwner(fresh, issue.PatchMethod), callerAssembly));
        }
    }

    /// <summary>The first assembly on the stack that isn't Harmony, MonoMod, the runtime or this module: the mod that asked for the patch.</summary>
    private static Assembly? FindCaller()
    {
        var self = typeof(V3CompatScanner).Assembly;
        var harmony = typeof(HarmonyLib.Harmony).Assembly;
        foreach (var frame in new StackTrace(false).GetFrames() ?? [])
        {
            var assembly = frame.GetMethod()?.DeclaringType?.Assembly;
            if (assembly is null || assembly == self || assembly == harmony || assembly == typeof(object).Assembly) continue;
            var name = assembly.GetName().Name ?? string.Empty;
            if (name.StartsWith("MonoMod.", StringComparison.Ordinal) || name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Mono.", StringComparison.Ordinal)) continue;
            return assembly;
        }
        return null;
    }

    private void AddFinding(CompatIssue issue, string? harmonyId, Assembly? caller)
    {
        var assembly = issue.PatchMethod?.DeclaringType?.Assembly ?? issue.Assembly;
        var module = (assembly is null ? null : GetModule(assembly)) ?? (caller is null ? null : GetModule(caller));
        var callerModule = caller is null ? null : GetModule(caller);
        var patchMethod = issue.PatchMethod is null ? null : $"{issue.PatchMethod.DeclaringType?.FullName?.Replace('+', '.')}.{issue.PatchMethod.Name}";
        var target = issue.Target is null ? null : V3CompatFormatting.FormatMethod(issue.Target);

        var key = $"{issue.RuleId}|{patchMethod}|{target}|{assembly?.FullName}|{issue.Message}";
        if (!_findingKeys.Add(key)) return;

        _findings.Add(new CompatFinding(
            issue.RuleId,
            issue.Severity,
            module?.Id ?? UnknownModule,
            module?.Name ?? UnknownModule,
            harmonyId,
            callerModule?.Id ?? caller?.GetName().Name,
            patchMethod,
            target,
            assembly?.GetName().Name ?? "unknown",
            assembly?.GetReferencedAssemblies().FirstOrDefault(x => x.Name == "0Harmony")?.Version,
            issue.Message));
    }

    private static string? FindOwner(PatchSet patches, MethodInfo? patchMethod) =>
        patchMethod is null ? null : patches.All().FirstOrDefault(x => x.PatchMethod == patchMethod)?.owner;

    private static bool IsModAssemblyUsingHarmony(Assembly assembly)
    {
        if (assembly.IsDynamic || assembly == typeof(V3CompatScanner).Assembly || assembly == typeof(HarmonyLib.Harmony).Assembly) return false;
        try
        {
            if (assembly.GetReferencedAssemblies().All(x => x.Name != "0Harmony")) return false;
            return GetModule(assembly) is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static ModuleInfoExtendedHelper? GetModule(Assembly assembly)
    {
        string location;
        try { location = assembly.Location; }
        catch (Exception) { return null; }
        if (string.IsNullOrEmpty(location)) return null;

        var fullPath = Path.GetFullPath(location);
        return ModuleInfoHelper.GetLoadedModules().FirstOrDefault(x =>
            !string.IsNullOrEmpty(x.Path) &&
            fullPath.StartsWith(Path.GetFullPath(x.Path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }
}
