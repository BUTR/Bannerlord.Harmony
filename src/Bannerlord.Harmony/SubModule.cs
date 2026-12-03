using Bannerlord.BUTR.Shared.Helpers;
using Bannerlord.Harmony.V3Compat;

using HarmonyLib;
using HarmonyLib.BUTR.Extensions;

using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

using Path = System.IO.Path;

namespace Bannerlord.Harmony;

public class SubModule : MBSubModuleBase
{
    private const uint COLOR_RED = 0xFF0000;
    private const uint COLOR_ORANGE = 0xFF8000;

    // We can't rely on EN since the game assumes that the default locale is always English
    private const string SWarningTitle = "{=qZXqV8GzUH}Warning from Bannerlord.Harmony!";
    private const string SErrorHarmonyNotFound = "{=EEVJa5azpB}Bannerlord.Harmony module was not found!";
    private const string SErrorHarmonyNotFirst = "{=NxkNTUUV32}Bannerlord.Harmony is not first in loading order!{EXPECT_ISSUES_WARNING}";

    private const string SErrorHarmonyWrongVersion = "{=Z4d2nSD38a}Loaded 0Harmony.dll version is wrong!{NL}Expected {P_VERSION}, but got {E_VERSION}!{EXPECT_ISSUES_WARNING}";
    private const string SErrorHarmonyLoadedFromAnotherPlace = "{=ASjx7sqkJs}0Harmony.dll was loaded from another location: {LOCATION}!{NL}It may be caused by a custom launcher or some other mod!{EXPECT_ISSUES_WARNING}";

    private const string SWarningExpectIssues = "{=xTeLdSrXk4}{NL}This is not recommended. Expect issues!{NL}If your game crashes and you had this warning, please, mention it in the bug report!";

    private const string SWarningV3CompatWillFail = "{=Vk3qH9mT2c}Bannerlord.Harmony: Harmony is updating to v3 soon, and at least {COUNT} of your mod(s) won't work with it. Please let their authors know so they can update them. Press Ctrl+Alt+H for details.";

    private const string SWarningMinVersion = "{=jhD6BVx78D}The current game version {GAME_VERSION} is not supported! Please upgrade your game to {MIN_GAME_VERSION} or higher!{EXPECT_ISSUES_WARNING}";

    private static readonly HarmonyRef Harmony = new("Bannerlord.Harmony.GauntletUISubModule");
    private static readonly HarmonyRef Harmony2 = new("Bannerlord.Harmony.UnpatchAll");

    private readonly V3CompatScanner _v3CompatScanner;
    private readonly DebugUI _debugUI;
    // Set once the main menu is up: modules are loaded, so findings can be attributed and reported
    private bool _v3CompatReady;
    private bool _v3CompatAssembliesScanned;
    private int _v3CompatAnnouncedModules;
    // Set when the main menu is entered; the warning is only ever shown there, never during gameplay
    private bool _v3CompatAnnounceAtMainMenu;

    public SubModule()
    {
        _v3CompatScanner = new V3CompatScanner();
        _debugUI = new DebugUI(_v3CompatScanner);
    }

    private static TextObject? GetExpectIssuesWarning() => new TextObject(SWarningExpectIssues).SetTextVariable("NL", Environment.NewLine);

    protected override void OnSubModuleLoad()
    {
        base.OnSubModuleLoad();

        ValidateHarmony();

        Harmony2.Patch(
            SymbolExtensions2.GetMethodInfo((HarmonyLib.Harmony x) => x.UnpatchAll(null)),
            prefix: new HarmonyMethod(typeof(SubModule), nameof(UnpatchAllPrefix)));

        // We are first in the load order, so this hooks Harmony before any other mod patches
        try
        {
            _v3CompatScanner.Install();
        }
        catch (Exception e)
        {
            TaleWorlds.Library.Debug.Print($"[Bannerlord.Harmony] Could not start the Harmony 3 compatibility check: {e}");
        }
    }

    protected override void OnBeforeInitialModuleScreenSetAsRoot()
    {
        base.OnBeforeInitialModuleScreenSetAsRoot();

        Harmony.Patch(
            AccessTools2.Method(typeof(MBSubModuleBase), "OnBeforeInitialModuleScreenSetAsRoot"),
            postfix: new HarmonyMethod(typeof(SubModule), nameof(OnBeforeInitialModuleScreenSetAsRootPostfix)));

        ValidateGameVersion();

        // Every module's OnBeforeInitialModuleScreenSetAsRoot runs in the same loop, so from the next tick all of them are loaded
        _v3CompatReady = true;
    }

    public override void OnInitialState()
    {
        base.OnInitialState();

        // Called each time the main menu is entered, at startup and when returning from a game.
        // We are first in the load order, so wait for the next tick: by then every module's OnInitialState has run.
        _v3CompatAnnounceAtMainMenu = true;
    }

    protected override void OnApplicationTick(float dt)
    {
        base.OnApplicationTick(dt);

        if ((Input.IsKeyDown(InputKey.LeftControl) || Input.IsKeyDown(InputKey.RightControl)) &&
            (Input.IsKeyDown(InputKey.LeftAlt) || Input.IsKeyDown(InputKey.RightAlt)) &&
            Input.IsKeyPressed(InputKey.H))
        {
            _debugUI.Visible = !_debugUI.Visible;
        }

        _debugUI.Update(dt);

        ReportV3Compatibility();
    }

    private void ReportV3Compatibility()
    {
        if (!_v3CompatReady) return;
        try
        {
            if (!_v3CompatAssembliesScanned)
            {
                _v3CompatAssembliesScanned = true;
                _v3CompatScanner.ScanAssemblies();
                if (!_v3CompatScanner.IsHooked)
                    _v3CompatScanner.Sweep();
            }

            // The hook queues issues as mods patch, including later on, e.g. when a campaign starts.
            // Flushed every tick so the debug UI stays current; the report file is only written on request, from the debug UI.
            if (_v3CompatScanner.HasPending)
                _v3CompatScanner.Flush();

            if (_v3CompatAnnounceAtMainMenu)
            {
                _v3CompatAnnounceAtMainMenu = false;
                AnnounceV3Compatibility();
            }
        }
        catch (Exception e)
        {
            TaleWorlds.Library.Debug.Print($"[Bannerlord.Harmony] Harmony 3 compatibility scan failed: {e}");
        }
    }

    /// <summary>
    /// Players can't fix these, so this must not be annoying: one chat line, only at the main menu, never during gameplay,
    /// only for mods that will fail, and only when that count grew since the last time it was shown.
    /// So it shows once at startup, and again on returning to the main menu only if a game found more such mods.
    /// Behavior changes are aimed at mod authors and appear only in the debug UI and the report.
    /// </summary>
    private void AnnounceV3Compatibility()
    {
        var modules = _v3CompatScanner.Findings.Where(x => x.Severity == CompatSeverity.WillFail).Select(x => x.ModuleId).Distinct().Count();
        if (modules <= _v3CompatAnnouncedModules) return;
        _v3CompatAnnouncedModules = modules;

        var text = new TextObject(SWarningV3CompatWillFail).SetTextVariable("COUNT", modules);
        InformationManager.DisplayMessage(new InformationMessage(text.ToString(), Color.FromUint(COLOR_ORANGE)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void OnBeforeInitialModuleScreenSetAsRootPostfix(MBSubModuleBase __instance)
    {
        if (__instance.GetType().Name.Contains("GauntletUISubModule"))
        {
            // OnBeforeInitialModuleScreenSetAsRoot will be called before the Native modules
            // will be able to initialize the chat system we use to log info.
            ValidateLoadOrder();
            Harmony.Unpatch(
                AccessTools2.Method(typeof(MBSubModuleBase), "OnBeforeInitialModuleScreenSetAsRoot"),
                HarmonyPatchType.All,
                Harmony.Id);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool UnpatchAllPrefix(string? harmonyID) => harmonyID is not null;

    private static void ValidateLoadOrder()
    {
        var loadedModules = ModuleInfoHelper.GetLoadedModules().ToList();
        var harmonyModule = loadedModules.SingleOrDefault(x => x.Id == "Bannerlord.Harmony");
        var harmonyModuleIndex = harmonyModule is not null ? loadedModules.IndexOf(harmonyModule) : -1;
        if (harmonyModuleIndex == -1)
            InformationManager.DisplayMessage(new InformationMessage(new TextObject(SErrorHarmonyNotFound).ToString(), Color.FromUint(COLOR_RED)));
        if (harmonyModuleIndex != 0)
        {
            var textObject = new TextObject(SErrorHarmonyNotFirst).SetTextVariable("EXPECT_ISSUES_WARNING", GetExpectIssuesWarning());
            InformationManager.DisplayMessage(new InformationMessage(textObject?.ToString() ?? "ERROR", Color.FromUint(COLOR_RED)));
        }
    }

    private static void ValidateHarmony()
    {
        var harmonyType = typeof(HarmonyMethod);

        var currentExistingHarmony = harmonyType.Assembly;
        var currentHarmonyVersion = currentExistingHarmony.GetName().Version ?? new Version(0, 0);
        var requiredHarmonyVersion = typeof(SubModule).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(x => x.Key == "HarmonyVersion") is { } attr
            ? Version.TryParse(attr.Value, out var v)
                ? v
                : new Version(0, 0)
            : new Version(0, 0);

        var sb = new StringBuilder();
        var harmonyModule = ModuleInfoHelper.GetModuleByType(harmonyType);
        if (harmonyModule is null)
        {
            if (sb.Length != 0) sb.AppendLine();
            var textObject = new TextObject(SErrorHarmonyLoadedFromAnotherPlace);
            textObject.SetTextVariable("LOCATION", new TextObject(string.IsNullOrEmpty(currentExistingHarmony.Location) ? string.Empty : Path.GetFullPath(currentExistingHarmony.Location)));
            textObject.SetTextVariable("EXPECT_ISSUES_WARNING", GetExpectIssuesWarning());
            textObject.SetTextVariable("NL", Environment.NewLine);
            sb.AppendLine(textObject.ToString());
        }

        if (requiredHarmonyVersion.CompareTo(currentHarmonyVersion) != 0)
        {
            if (sb.Length != 0) sb.AppendLine();
            var textObject = new TextObject(SErrorHarmonyWrongVersion);
            textObject.SetTextVariable("P_VERSION", new TextObject(requiredHarmonyVersion.ToString()));
            textObject.SetTextVariable("E_VERSION", new TextObject(currentHarmonyVersion.ToString()));
            textObject.SetTextVariable("EXPECT_ISSUES_WARNING", GetExpectIssuesWarning());
            textObject.SetTextVariable("NL", Environment.NewLine);
            sb.AppendLine(textObject.ToString());
        }

        if (sb.Length > 0)
        {
            Task.Run(() => MessageBox.Show(sb.ToString(),
                new TextObject(SWarningTitle).ToString(), MessageBoxButtons.OK));
        }
    }

    private static void ValidateGameVersion()
    {
        if (ApplicationVersionHelper.GameVersion() is not { } gameVersion)
            return;

        if (!ApplicationVersionHelper.TryParse("v1.0.0", out var v100Version))
            return;

        if (!ApplicationVersionHelper.TryParse("v1.2.7", out var v127Version))
            return;

        if (ApplicationPlatform.CurrentPlatform is Platform.GDKDesktop)
        {
            if (gameVersion < v127Version)
            {
                InformationManager.DisplayMessage(new InformationMessage(new TextObject(SWarningMinVersion)
                    .SetTextVariable("GAME_VERSION", gameVersion.ToString())
                    .SetTextVariable("MIN_GAME_VERSION", v127Version.ToString())
                    .SetTextVariable("EXPECT_ISSUES_WARNING", GetExpectIssuesWarning()).ToString(), Color.FromUint(COLOR_ORANGE)));
            }
        }
        if (ApplicationPlatform.CurrentPlatform is Platform.WindowsSteam or Platform.WindowsGOG or Platform.WindowsEpic or Platform.WindowsNoPlatform or Platform.LinuxNoPlatform)
        {
            if (gameVersion < v100Version)
            {
                InformationManager.DisplayMessage(new InformationMessage(new TextObject(SWarningMinVersion)
                    .SetTextVariable("GAME_VERSION", gameVersion.ToString())
                    .SetTextVariable("MIN_GAME_VERSION", v100Version.ToString())
                    .SetTextVariable("EXPECT_ISSUES_WARNING", GetExpectIssuesWarning()).ToString(), Color.FromUint(COLOR_ORANGE)));
            }
        }
    }
}