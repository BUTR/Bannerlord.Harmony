using HarmonyLib;

using System;
using System.Reflection;

using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace Bannerlord.Harmony.V3CompatTest;

/// <summary>
/// Applies patches that Harmony 2 accepts and Harmony 3 refuses, so Bannerlord.Harmony's compatibility check has something to report.
/// Expected in-game: a chat line at the main menu, and in Ctrl+Alt+H > "Harmony 3 Compatibility" one entry per case
/// except Good_Prefix, plus Late_UnrelatedClass once a game is started. Results are also printed to the game log.
/// </summary>
public class SubModule : MBSubModuleBase
{
    private const string HarmonyIdPrefix = "Bannerlord.Harmony.V3CompatTest.";

    private bool _lateApplied;

    protected override void OnSubModuleLoad()
    {
        base.OnSubModuleLoad();

        foreach (var c in Cases.Early)
            Apply(c);

        // Referenced so the IL scan can find it; the value doesn't matter
        _ = RuntimeCheck.IsNetCore();
    }

    protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
    {
        base.OnGameStart(game, gameStarterObject);

        if (_lateApplied) return;
        _lateApplied = true;
        foreach (var c in Cases.Late)
            Apply(c);
    }

    private static void Apply((string Name, string Expected, MethodBase Target, MethodInfo Patch, HarmonyPatchType Kind) c)
    {
        try
        {
            var harmony = new HarmonyLib.Harmony(HarmonyIdPrefix + c.Name);
            var method = new HarmonyMethod(c.Patch);
            switch (c.Kind)
            {
                case HarmonyPatchType.Prefix: harmony.Patch(c.Target, prefix: method); break;
                case HarmonyPatchType.Postfix: harmony.Patch(c.Target, postfix: method); break;
                case HarmonyPatchType.Finalizer: harmony.Patch(c.Target, finalizer: method); break;
                default: throw new NotSupportedException(c.Kind.ToString());
            }
            Debug.Print($"[V3CompatTest] Applied {c.Name}, expect {c.Expected}");
        }
        catch (Exception e)
        {
            // Harmony 2 refused it, so the check can't see it either
            Debug.Print($"[V3CompatTest] Harmony 2 refused {c.Name}: {e.GetType().Name}: {e.Message}");
        }
    }
}
