using Bannerlord.BUTR.Shared.Extensions;
using Bannerlord.BUTR.Shared.Helpers;
using Bannerlord.Harmony.V3Compat;

using HarmonyLib;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;

using TaleWorlds.Engine;

namespace Bannerlord.Harmony;

// Original idea taken from BannerlordCoop
// https://github.com/Bannerlord-Coop-Team/BannerlordCoop/blob/95606e899763b71f62ed5a0fcfcb2e2d8c1b7e92/source/Coop/Mod/DebugUtil/DebugUI.cs
public class DebugUI
{
    private record HarmonyPatches
    {
        public ICollection<Patch> Prefixes { get; } = new List<Patch>();
        public ICollection<Patch> Postfixes { get; } = new List<Patch>();
        public ICollection<Patch> Transpilers { get; } = new List<Patch>();
        public ICollection<Patch> Finalizers { get; } = new List<Patch>();
    }

    private static readonly string _windowTitle = "Harmony Debug UI";
    private static readonly string _displayModeChoises = "Patch List\0Patch List Grouped by Modules\0Harmony 3 Compatibility\0";

    private readonly V3CompatScanner _v3CompatScanner;
    private bool _reportFailed;

    public DebugUI(V3CompatScanner v3CompatScanner) => _v3CompatScanner = v3CompatScanner;

    public bool Visible { get; set; }

    private int _displayModeChoisesIndex;
    private float _timeCounter;
    private readonly Dictionary<string, Dictionary<MethodBase, HarmonyPatches>> _patchesByModule = new();

    public void Update(float dt)
    {
        if (Visible)
        {
            Begin();
            AddButtons();
            DisplayPatchedMethods();
            End();

            _timeCounter += dt;
            if (_timeCounter >= 3F)
            {
                _timeCounter = 0F;

                _patchesByModule.Clear();
                foreach (var originalMethod in HarmonyLib.Harmony.GetAllPatchedMethods())
                {
                    var patches = HarmonyLib.Harmony.GetPatchInfo(originalMethod);
                    if (originalMethod is null || patches is null) continue;

                    foreach (var patch in patches.Prefixes)
                    {
                        if (patch.PatchMethod.DeclaringType is null) continue;

                        var moduleInfo = ModuleInfoHelper.GetModuleByType(patch.PatchMethod.DeclaringType);
                        var moduleId = moduleInfo is null ? "NOT WITHIN A MODULE" : moduleInfo.Id;

                        if (!_patchesByModule.TryGetValue(moduleId, out var list))
                        {
                            list = new Dictionary<MethodBase, HarmonyPatches>();
                            _patchesByModule.Add(moduleId, list);
                        }
                        if (!list.TryGetValue(originalMethod, out var hPatches))
                        {
                            hPatches = new HarmonyPatches();
                            list.Add(originalMethod, hPatches);
                        }
                        hPatches.Prefixes.Add(patch);
                    }

                    foreach (var patch in patches.Postfixes)
                    {
                        if (patch.PatchMethod.DeclaringType is null) continue;

                        var moduleInfo = ModuleInfoHelper.GetModuleByType(patch.PatchMethod.DeclaringType);
                        var moduleId = moduleInfo is null ? "NOT WITHIN A MODULE" : moduleInfo.Id;

                        if (!_patchesByModule.TryGetValue(moduleId, out var list))
                        {
                            list = new Dictionary<MethodBase, HarmonyPatches>();
                            _patchesByModule.Add(moduleId, list);
                        }
                        if (!list.TryGetValue(originalMethod, out var hPatches))
                        {
                            hPatches = new HarmonyPatches();
                            list.Add(originalMethod, hPatches);
                        }
                        hPatches.Postfixes.Add(patch);
                    }

                    foreach (var patch in patches.Transpilers)
                    {
                        if (patch.PatchMethod.DeclaringType is null) continue;

                        var moduleInfo = ModuleInfoHelper.GetModuleByType(patch.PatchMethod.DeclaringType);
                        var moduleId = moduleInfo is null ? "NOT WITHIN A MODULE" : moduleInfo.Id;

                        if (!_patchesByModule.TryGetValue(moduleId, out var list))
                        {
                            list = new Dictionary<MethodBase, HarmonyPatches>();
                            _patchesByModule.Add(moduleId, list);
                        }
                        if (!list.TryGetValue(originalMethod, out var hPatches))
                        {
                            hPatches = new HarmonyPatches();
                            list.Add(originalMethod, hPatches);
                        }
                        hPatches.Transpilers.Add(patch);
                    }

                    foreach (var patch in patches.Finalizers)
                    {
                        if (patch.PatchMethod.DeclaringType is null) continue;

                        var moduleInfo = ModuleInfoHelper.GetModuleByType(patch.PatchMethod.DeclaringType);
                        var moduleId = moduleInfo is null ? "NOT WITHIN A MODULE" : moduleInfo.Id;

                        if (!_patchesByModule.TryGetValue(moduleId, out var list))
                        {
                            list = new Dictionary<MethodBase, HarmonyPatches>();
                            _patchesByModule.Add(moduleId, list);
                        }
                        if (!list.TryGetValue(originalMethod, out var hPatches))
                        {
                            hPatches = new HarmonyPatches();
                            list.Add(originalMethod, hPatches);
                        }
                        hPatches.Finalizers.Add(patch);
                    }
                }
            }
        }
    }

    private void DisplayPatchedMethods()
    {
        switch (_displayModeChoisesIndex)
        {
            case 0:
                if (!Imgui.TreeNode("Patch List")) return;
                DisplayPatchList();
                Imgui.TreePop();
                break;
            case 1:
                if (!Imgui.TreeNode("Patch List Grouped by Modules")) return;
                DisplayPatchListGroupedByModules();
                Imgui.TreePop();
                break;
            case 2:
                DisplayV3Compatibility();
                break;
        }
    }

    private void DisplayPatchList()
    {
        foreach (var (originalMethod, patches) in _patchesByModule.SelectMany(x => x.Value))
        {
            DisplayOriginalWithPatches(originalMethod, patches);
        }
    }

    private void DisplayPatchListGroupedByModules()
    {
        foreach (var (moduleId, patchesDictionary) in _patchesByModule)
        {
            if (!Imgui.TreeNode(moduleId)) continue;

            foreach (var (originalMethod, patches) in patchesDictionary)
            {
                DisplayOriginalWithPatches(originalMethod, patches);
            }
            Imgui.TreePop();
        }
    }

    [SuppressMessage("ReSharper", "PossibleMultipleEnumeration")]
    private static void DisplayOriginalWithPatches(MethodBase originalMethod, HarmonyPatches patches)
    {
        var allPatches = patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Transpilers).Concat(patches.Finalizers);

        if (!allPatches.Any() || !Imgui.TreeNode(originalMethod.FullDescription())) return;

        Imgui.Columns(7);
        Imgui.Text("Type");
        foreach (var _ in patches.Prefixes) Imgui.Text("Prefix");
        foreach (var _ in patches.Postfixes) Imgui.Text("Postfix");
        foreach (var _ in patches.Transpilers) Imgui.Text("Transpiler");
        foreach (var _ in patches.Finalizers) Imgui.Text("Finalizer");

        Imgui.NextColumn();
        Imgui.Text("Owner");
        foreach (var patch in allPatches) Imgui.Text(patch.owner);

        Imgui.NextColumn();
        Imgui.Text("Method");
        foreach (var patch in allPatches) Imgui.Text($"{patch.PatchMethod.DeclaringType!.FullName}.{patch.PatchMethod.Name}");

        Imgui.NextColumn();
        Imgui.Text("Index");
        foreach (var patch in allPatches) Imgui.Text($"{patch.index}");

        Imgui.NextColumn();
        Imgui.Text("Priority");
        foreach (var patch in allPatches) Imgui.Text($"{patch.priority}");

        Imgui.NextColumn();
        Imgui.Text("Before");
        foreach (var patch in allPatches) Imgui.Text($"{string.Join(",", patch.before)}");

        Imgui.NextColumn();
        Imgui.Text("After");
        Imgui.Separator();
        foreach (var patch in allPatches) Imgui.Text($"{string.Join(",", patch.after)}");

        Imgui.Columns();

        Imgui.TreePop();
    }

    private void DisplayV3Compatibility()
    {
        var findings = _v3CompatScanner.Findings;
        Imgui.Text(_v3CompatScanner.IsHooked
            ? "Patches are checked as they are applied. Rules follow Harmony 3.0.0-rc.9."
            : "Harmony hook unavailable: only patches present at the main menu were checked.");
        Imgui.Text($"Will fail: {findings.Count(x => x.Severity == CompatSeverity.WillFail)}   " +
                   $"Behavior changes: {findings.Count(x => x.Severity == CompatSeverity.BehaviorChange)}   " +
                   $"Info: {findings.Count(x => x.Severity == CompatSeverity.Info)}");

        // Reports are only written on request, each to a new file
        if (Imgui.SmallButton("Generate report"))
        {
            var written = V3CompatReport.Write(_v3CompatScanner);
            _reportFailed = written is null;
            if (written is not null)
                OpenFile(written);
        }
        if (_reportFailed)
            Imgui.Text("The report could not be written; see the game log.");
        else if (V3CompatReport.LastWrittenPath is { } path)
        {
            Imgui.Text($"Last report: {path}");
            if (Imgui.SmallButton("Open report"))
                OpenFile(path);
        }
        Imgui.Text($"How to fix: {CompatRuleIds.GuideUrl}");
        if (Imgui.SmallButton("Open fix guide"))
            OpenFile(CompatRuleIds.GuideUrl);
        Imgui.Separator();

        if (findings.Count == 0)
        {
            Imgui.Text("No compatibility issues found.");
            return;
        }

        foreach (var module in findings.GroupBy(x => (x.ModuleId, x.ModuleName)).OrderBy(x => x.Min(y => y.Severity)).ThenBy(x => x.Key.ModuleName))
        {
            var willFail = module.Count(x => x.Severity == CompatSeverity.WillFail);
            var behaviorChange = module.Count(x => x.Severity == CompatSeverity.BehaviorChange);
            var info = module.Count(x => x.Severity == CompatSeverity.Info);
            var summary = V3CompatFormatting.FormatCounts(willFail, behaviorChange, info, includeZeros: false);
            if (!Imgui.TreeNode($"{module.Key.ModuleName} ({module.Key.ModuleId})  [{summary}]")) continue;

            var index = 0;
            foreach (var finding in module.OrderBy(x => x.Severity).ThenBy(x => x.RuleId))
            {
                // Labels must be unique within a tree; ImGui ignores everything after ##
                if (Imgui.TreeNode($"[{V3CompatFormatting.FormatSeverity(finding.Severity)}] {finding.RuleId}  {finding.PatchMethod ?? finding.AssemblyName}##{index++}"))
                {
                    if (finding.TargetMethod is not null) Imgui.Text($"Target:      {finding.TargetMethod}");
                    if (finding.PatchMethod is not null) Imgui.Text($"Patch:       {finding.PatchMethod}");
                    if (finding.HarmonyId is not null) Imgui.Text($"Harmony ID:  {finding.HarmonyId}");
                    if (finding.PatchedFrom is not null && finding.PatchedFrom != finding.ModuleId) Imgui.Text($"Applied by:  {finding.PatchedFrom}");
                    Imgui.Text($"Assembly:    {finding.AssemblyName} (0Harmony {finding.BuiltAgainstHarmony?.ToString() ?? "unknown"})");
                    Imgui.Text(finding.Message);
                    Imgui.Text($"How to fix:  {CompatRuleIds.GuideUrlFor(finding.RuleId)}");
                    if (Imgui.SmallButton($"Open fix guide##{index}"))
                        OpenFile(CompatRuleIds.GuideUrlFor(finding.RuleId));
                    Imgui.TreePop();
                }
            }
            Imgui.TreePop();
        }
    }

    /// <summary>Opens a file or a URL with the default app.</summary>
    private static void OpenFile(string pathOrUrl)
    {
        try
        {
            var isUrl = pathOrUrl.StartsWith("https://", StringComparison.Ordinal);
            if (isUrl || File.Exists(pathOrUrl))
                Process.Start(new ProcessStartInfo(pathOrUrl) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Not available on every platform (e.g. Xbox); the path or URL is shown as text
        }
    }

    private void Begin()
    {
        Imgui.BeginMainThreadScope();
        Imgui.Begin(_windowTitle);
    }

    private void AddButtons()
    {
        Imgui.NewLine();
        Imgui.SameLine(20);
        if (Imgui.SmallButton("Close DebugUI"))
        {
            Visible = false;
        }

        Imgui.NewLine();
        Imgui.SameLine(20);
        Imgui.Combo("Display Mode", ref _displayModeChoisesIndex, _displayModeChoises);

        Imgui.NewLine();
    }

    private void End()
    {
        Imgui.End();
        Imgui.EndMainThreadScope();
    }
}