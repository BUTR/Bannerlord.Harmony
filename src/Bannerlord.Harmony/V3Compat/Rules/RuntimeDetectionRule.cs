using HarmonyLib;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Bannerlord.Harmony.V3Compat.Rules;

/// <summary>
/// Harmony 3 computes AccessTools.IsNetCoreRuntime and IsNetFrameworkRuntime from the core library instead of
/// RuntimeInformation.FrameworkDescription. Reports mods that read a property whose value changes in this process.
/// On the Windows (.NET Framework) build nothing changes; on the Xbox/Game Pass (.NET) build IsNetCoreRuntime becomes true.
/// </summary>
internal sealed class RuntimeDetectionRule : IAssemblyRule
{
    private readonly List<(MethodInfo Getter, bool V2Value, bool V3Value)> _changed = [];

    public RuntimeDetectionRule()
    {
        // Harmony 3.0.0-rc.9 AccessTools: IsMonoRuntime is false && coreLibrary == "mscorlib" / "System.Private.CoreLib"
        var coreLibrary = typeof(object).Assembly.GetName().Name;
        var v3NetFramework = !AccessTools.IsMonoRuntime && coreLibrary == "mscorlib";
        var v3NetCore = !AccessTools.IsMonoRuntime && coreLibrary == "System.Private.CoreLib";

        Add(nameof(AccessTools.IsNetFrameworkRuntime), AccessTools.IsNetFrameworkRuntime, v3NetFramework);
        Add(nameof(AccessTools.IsNetCoreRuntime), AccessTools.IsNetCoreRuntime, v3NetCore);

        void Add(string property, bool v2Value, bool v3Value)
        {
            if (v2Value != v3Value && AccessTools.PropertyGetter(typeof(AccessTools), property) is { } getter)
                _changed.Add((getter, v2Value, v3Value));
        }
    }

    public bool IsApplicable => _changed.Count > 0;

    public IEnumerable<CompatIssue> Check(Assembly assembly)
    {
        if (!IsApplicable) return [];

        var module = assembly.ManifestModule;
        var tokens = FindMemberReferenceTokens(module);
        if (tokens.Count == 0) return [];

        var issues = new List<CompatIssue>();
        foreach (var method in GetMethods(assembly))
        {
            byte[]? il;
            try { il = method.GetMethodBody()?.GetILAsByteArray(); }
            catch (Exception) { continue; }
            if (il is null) continue;

            foreach (var (token, changed) in tokens)
            {
                if (!ContainsCall(il, token)) continue;
                var owner = method.DeclaringType?.FullName?.Replace('+', '.') ?? "<global>";
                issues.Add(new CompatIssue(CompatRuleIds.RuntimeDetection, CompatSeverity.BehaviorChange,
                    $"{owner}.{method.Name} reads AccessTools.{changed.Getter.Name.Substring(4)}, which changes from {changed.V2Value.ToString().ToLowerInvariant()} (Harmony 2) to {changed.V3Value.ToString().ToLowerInvariant()} (Harmony 3) on this game build.",
                    Assembly: assembly));
            }
        }
        return issues;
    }

    /// <summary>MemberRef tokens (table 0x0A) of the module that resolve to a changed getter.</summary>
    private List<(int Token, (MethodInfo Getter, bool V2Value, bool V3Value) Changed)> FindMemberReferenceTokens(Module module)
    {
        var result = new List<(int, (MethodInfo, bool, bool))>();
        var failuresInARow = 0;
        for (var row = 1; row < 0x00FFFFFF && failuresInARow < 256; row++)
        {
            var token = 0x0A000000 | row;
            MemberInfo? member;
            try
            {
                member = module.ResolveMember(token);
                failuresInARow = 0;
            }
            catch (ArgumentOutOfRangeException)
            {
                // Past the end of the MemberRef table
                break;
            }
            catch (Exception)
            {
                // Generic context required, or a reference to something that isn't loaded.
                // The runtimes don't agree on the exception for a token past the end, hence the counter.
                failuresInARow++;
                continue;
            }

            foreach (var changed in _changed)
            {
                if (member is MethodInfo method && method.MetadataToken == changed.Getter.MetadataToken && method.Module == changed.Getter.Module)
                    result.Add((token, changed));
            }
        }
        return result;
    }

    // call <token>. Matching raw bytes can in theory hit an unrelated operand that happens to contain the same bytes; acceptable for an informational rule.
    private static bool ContainsCall(byte[] il, int token)
    {
        for (var i = 0; i + 4 < il.Length; i++)
        {
            if (il[i] != 0x28) continue;
            if (BitConverter.ToInt32(il, i + 1) == token) return true;
        }
        return false;
    }

    private static IEnumerable<MethodBase> GetMethods(Assembly assembly)
    {
        Type?[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { types = e.Types; }

        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in types.OfType<Type>())
        {
            MethodBase[] methods;
            try { methods = type.GetMethods(flags).Cast<MethodBase>().Concat(type.GetConstructors(flags)).ToArray(); }
            catch (Exception) { continue; }
            foreach (var method in methods)
                yield return method;
        }
    }
}
