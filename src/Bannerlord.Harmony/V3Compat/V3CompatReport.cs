using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

using TaleWorlds.Library;

using Path = System.IO.Path;

namespace Bannerlord.Harmony.V3Compat;

/// <summary>Writes the scanner's findings to a report file. The in-game presentation is built on top of <see cref="V3CompatScanner.Findings"/>.</summary>
internal static class V3CompatReport
{
    private const string DirectoryName = "Harmony Compatibility Reports";
    private const string FileNamePrefix = "Bannerlord.Harmony.V3Compat";

    /// <summary>Where the report was last written, or null if it wasn't.</summary>
    public static string? LastWrittenPath { get; private set; }

    public static string Format(V3CompatScanner scanner)
    {
        var findings = scanner.Findings;
        var sb = new StringBuilder();
        var willFailTotal = findings.Count(x => x.Severity == CompatSeverity.WillFail);
        var behaviorTotal = findings.Count(x => x.Severity == CompatSeverity.BehaviorChange);
        var infoTotal = findings.Count(x => x.Severity == CompatSeverity.Info);

        sb.AppendLine("Harmony 3 Compatibility Report");
        sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss} | Harmony {typeof(HarmonyLib.Harmony).Assembly.GetName().Version} | Mode: {(scanner.IsHooked ? "live hook" : "sweep (hook unavailable)")}");
        sb.AppendLine($"Summary:   {V3CompatFormatting.FormatCounts(willFailTotal, behaviorTotal, infoTotal, includeZeros: true)}");
        sb.AppendLine($"Guide:     {CompatRuleIds.GuideUrl}");
        sb.AppendLine();

        if (findings.Count == 0)
        {
            sb.AppendLine("No compatibility issues found.");
        }
        else
        {
            const string divider = "================================================================================";
            foreach (var module in findings.GroupBy(x => (x.ModuleId, x.ModuleName)).OrderBy(x => x.Min(y => y.Severity)).ThenBy(x => x.Key.ModuleId))
            {
                var assemblies = module.Select(x => (x.AssemblyName, x.BuiltAgainstHarmony)).Distinct().ToList();
                var modWillFail = module.Count(x => x.Severity == CompatSeverity.WillFail);
                var modBehavior = module.Count(x => x.Severity == CompatSeverity.BehaviorChange);
                var modInfo = module.Count(x => x.Severity == CompatSeverity.Info);

                sb.AppendLine(divider);
                sb.AppendLine($"{module.Key.ModuleName} ({module.Key.ModuleId})");
                if (assemblies.Count == 1)
                {
                    sb.AppendLine($"Assembly: {FormatAssembly(assemblies[0].AssemblyName, assemblies[0].BuiltAgainstHarmony)}");
                }
                else
                {
                    sb.AppendLine($"Assemblies: {string.Join(", ", assemblies.Select(a => FormatAssembly(a.AssemblyName, a.BuiltAgainstHarmony)))}");
                }
                sb.AppendLine($"Issues:   {V3CompatFormatting.FormatCounts(modWillFail, modBehavior, modInfo, includeZeros: false)}");
                sb.AppendLine(divider);
                sb.AppendLine();

                var index = 0;
                foreach (var finding in module.OrderBy(x => x.Severity).ThenBy(x => x.RuleId))
                {
                    var prefix = $"{++index}. ";
                    var indent = new string(' ', prefix.Length);

                    sb.AppendLine($"{prefix}[{V3CompatFormatting.FormatSeverity(finding.Severity)}] {finding.RuleId}");
                    if (finding.PatchMethod is not null)
                    {
                        var showHarmonyId = finding.HarmonyId is not null
                            && !finding.PatchMethod.StartsWith(finding.HarmonyId + ".", StringComparison.Ordinal)
                            && !string.Equals(finding.HarmonyId, finding.ModuleId, StringComparison.Ordinal);
                        sb.AppendLine($"{indent}Patch:      {finding.PatchMethod}{(showHarmonyId ? $" (Harmony ID: {finding.HarmonyId})" : string.Empty)}");
                    }
                    if (finding.PatchedFrom is not null && finding.PatchedFrom != finding.ModuleId)
                        sb.AppendLine($"{indent}Applied by: {finding.PatchedFrom}");
                    if (finding.TargetMethod is not null)
                        sb.AppendLine($"{indent}Target:     {finding.TargetMethod}");
                    if (assemblies.Count > 1)
                        sb.AppendLine($"{indent}Assembly:   {FormatAssembly(finding.AssemblyName, finding.BuiltAgainstHarmony)}");
                    sb.AppendLine($"{indent}Issue:      {finding.Message}");
                    sb.AppendLine();
                }
            }

            var ruleIds = findings.Select(x => x.RuleId).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            sb.AppendLine("--------------------------------------------------------------------------------");
            sb.AppendLine("Rule Reference");
            foreach (var ruleId in ruleIds)
                sb.AppendLine($"  {ruleId}: {CompatRuleIds.GuideUrlFor(ruleId)}");
            sb.AppendLine();
        }

        if (scanner.Log.Count > 0)
        {
            sb.AppendLine("--------------------------------------------------------------------------------");
            sb.AppendLine("Not Checked");
            foreach (var line in scanner.Log)
                sb.AppendLine($"  - {line}");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string FormatAssembly(string assemblyName, Version? harmonyVersion) =>
        $"{assemblyName} (0Harmony {harmonyVersion?.ToString() ?? "unknown"})";

    /// <summary>Writes a new report file. Only on request, from the debug UI; an existing report is never overwritten.</summary>
    /// <returns>The path written to, or null if the file could not be written.</returns>
    public static string? Write(V3CompatScanner scanner)
    {
        var text = Format(scanner);
        try
        {
            // The game's user folder, e.g. Documents\Mount and Blade II Bannerlord\Harmony Compatibility Reports on Steam.
            // Utilities.GetLocalOutputPath() is ProgramData, where the game logs go, so it isn't used here.
            var file = CreateNewFile();
            var path = FileHelper.GetFileFullPath(file);

            var result = FileHelper.SaveFileString(file, text);
            if (result != SaveResult.Success)
                throw new IOException($"{result}: {FileHelper.GetError()}");

            return LastWrittenPath = path;
        }
        catch (Exception e)
        {
            TaleWorlds.Library.Debug.Print($"[Bannerlord.Harmony] Could not write the Harmony 3 compatibility report: {e.Message}");
            TaleWorlds.Library.Debug.Print(text);
            return null;
        }
    }

    /// <summary>A file name that doesn't exist yet, e.g. Bannerlord.Harmony.V3Compat_2026-12-03_16-52-07.txt.</summary>
    private static PlatformFilePath CreateNewFile()
    {
        var directory = new PlatformDirectoryPath(PlatformFileType.User, DirectoryName);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);

        var file = new PlatformFilePath(directory, $"{FileNamePrefix}_{stamp}.txt");
        if (Path.GetDirectoryName(FileHelper.GetFileFullPath(file)) is { } fullDirectory)
            Directory.CreateDirectory(fullDirectory);

        // Two reports generated in the same second must not share a file
        for (var n = 2; FileHelper.FileExists(file); n++)
            file = new PlatformFilePath(directory, $"{FileNamePrefix}_{stamp}_{n}.txt");
        return file;
    }
}
