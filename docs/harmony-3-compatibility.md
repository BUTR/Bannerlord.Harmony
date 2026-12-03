# Preparing your mod for Harmony 3

Bannerlord.Harmony is upgrading from Harmony 2 to Harmony 3. Because Harmony 3 keeps the Harmony 2 API intact, existing mods will still load without needing a recompile.

> **You don't need to upgrade your mod to Harmony 3.** You can keep referencing `Lib.Harmony` 2.x. Mods built against Harmony 2 are fully supported on Harmony 3, and every fix in this guide works with the Harmony 2 API.

What does change is that Harmony 3 is much stricter about **patch parameter types**. Patches that Harmony 2 silently accepted can now throw an exception when applied, and if your mod uses `PatchAll()`, a single rejected patch will usually prevent the rest of your patches from being applied as well.

## Checking your mod

Bannerlord.Harmony already scans every patch against the Harmony 3 rules while you run the game on Harmony 2. You can view the results in two places:

- **In-game Debug UI:** Press **Ctrl+Alt+H** and set *Display Mode* to **Harmony 3 Compatibility**.
- **Report file:** Click **Generate report** in that Debug UI view. Each click writes a new timestamped file to `Documents\Mount and Blade II Bannerlord\Harmony Compatibility Reports\` (for example, `Bannerlord.Harmony.V3Compat_2026-12-03_16-52-07.txt`) and opens it. Older reports are never overwritten, so you can compare runs before and after a fix.

Each warning includes a rule ID from the table below. Once you fix a patch and re-check, the entry will disappear.

> **Note:** These checks are based on Harmony **3.0.0-rc.9** and will be updated when the final release ships.

| Rule | Severity | Summary |
|---|---|---|
| [HV3-B001](#hv3-b001) | Will fail | A patch parameter uses a type Harmony 3 cannot bind |
| [HV3-B002](#hv3-b002) | Will fail | `__args` is used on a method with a parameter that cannot be stored in `object[]` |
| [HV3-B003](#hv3-b003) | Will fail | `___field` accesses an instance field on a static method without a matching target instance |
| [HV3-C001](#hv3-c001) | Behavior change | `ref object` on a value-type parameter now writes changes back |
| [HV3-C002](#hv3-c002) | Behavior change | `AccessTools.IsNetCoreRuntime` changes value on the Xbox / Game Pass build |

---

## How Harmony 3 validates parameter types

For most parameters, Harmony 3 accepts the exact type as well as any type that could reasonably hold the same value:

- **Base or derived classes** of the real type (for example, `MBObjectBase` for a `Hero` parameter).
- **Interfaces**, unless one side is a `sealed` class that does not implement that interface.
- **`object` for value types** in places where Harmony supports boxing (method arguments, `__result`, and `__instance` for structs).
- **Other value types for value types** (like Harmony 2, Harmony 3 does not reject mismatches such as `int` vs. `long`).

Harmony 3 rejects:

- **Unrelated classes**, where neither type derives from the other.
- **Value/reference mismatches** where Harmony does not box (for example, `string x` for an `int` argument, or `object ___count` for an `int` field).
- **`ref` on read-only special parameters** that are passed as copies: `__originalMethod`, `__args`, `__exception`, and `__runOriginal`.

When in doubt, use the exact type from the original method's signature.

---

<a id="hv3-b001"></a>
## HV3-B001: Incompatible patch parameter type

The report tells you which parameter failed, what it is bound to (`__instance`, `argument 1 ('x')`, `field Foo.bar`, `__result`, etc.), what Harmony provides, what your patch requested, and why it was rejected. Below are the most common cases and how to fix them.

### Unrelated class

```csharp
// Original: void Hero.SetName(TextObject fullName, TextObject firstName)

// Broken:
static void Prefix(Clan __instance) { }     // Hero is not a Clan
static void Prefix(string fullName) { }     // TextObject is not a string

// Fixed:
static void Prefix(Hero __instance, TextObject fullName) { }
```

Use the actual type, a base class, or `object`. This also applies to indexed arguments (`__0`), arguments mapped with `[HarmonyArgument]`, and `ref` parameters.

### Value type requested as a reference type

```csharp
// Original: int Settlement.GetValue(int day)

// Broken:
static void Prefix(string day) { }          // A boxed int can never be a string

// Fixed:
static void Prefix(int day) { }
static void Prefix(object day) { }          // Also valid if you need it boxed
```

### Incompatible interface and sealed class

```csharp
// Original: void Foo.Bar(IFaction faction, SealedThing thing)

// Broken:
static void Prefix(SomeSealedClass faction) { } // Sealed class does not implement IFaction
static void Prefix(IFaction thing) { }          // SealedThing is sealed and does not implement IFaction
```

Use the declared parameter type, or an interface that the sealed class actually implements.

### `__instance` on a static method

```csharp
// Original: static int Campaign.GetSomething(int x)

// Broken:
static void Prefix(ref Campaign __instance) { } // Static methods have no instance to pass by ref
```

Remove the `__instance` parameter. If you share a single patch method across both static and instance targets, take `__instance` **by value** as a class type; Harmony will pass `null` for static methods.

### `ref` on `__originalMethod`, `__args`, `__exception`, or `__runOriginal`

Harmony passes these values to your patch as copies, so there is nothing to write back to:

```csharp
// Broken:
static void Prefix(ref MethodBase __originalMethod) { }
static void Prefix(ref object[] __args) { }
static void Prefix(ref bool __runOriginal) { }
static void Finalizer(ref Exception __exception) { }
```

Remove `ref`, and use Harmony's supported mechanisms to modify behavior:

```csharp
// Fixed:
static void Prefix(MethodBase __originalMethod) { }

// Modify elements inside __args rather than replacing the array itself
static void Prefix(object[] __args) { __args[0] = 5; }

// Return false from a Prefix to skip the original method (__runOriginal is read-only)
static bool Prefix() => false;

// Return an Exception (or null to suppress it) from a Finalizer
static Exception? Finalizer(Exception? __exception) => null;
```

### Finalizer return type

A finalizer's return value replaces the exception, so it must return either `void` or `Exception` (returning `null` suppresses the exception):

```csharp
// Broken:
static bool Finalizer() => false;

// Fixed:
static void Finalizer(Exception? __exception) { }
static Exception? Finalizer(Exception? __exception) => null;
```

### Passthrough postfix

A passthrough postfix (one that returns a value and takes the result as its first parameter) must match the original method's return type, since Harmony does not box value types here:

```csharp
// Original: int Hero.GetSkillValue(SkillObject skill)

// Broken:
static object Postfix(object result) => result;

// Fixed:
static int Postfix(int result) => result;
```

### Field injection (`___field`) type

Injected fields are not boxed, so value-type fields cannot be received as `object`:

```csharp
// Field: int Hero._gold

// Broken:
static void Prefix(object ____gold) { }

// Fixed:
static void Prefix(int ____gold) { }
static void Prefix(ref int ____gold) { ____gold += 100; }
```

### `__result` type

```csharp
// Original: Hero Clan.get_Leader()

// Broken:
static void Postfix(Settlement __result) { } // Unrelated class

// Fixed:
static void Postfix(Hero __result) { }
static void Postfix(ref Hero __result) { }
```

Use the original return type, a base class, or `object`.

---

<a id="hv3-b002"></a>
## HV3-B002: `__args` on a method with an unboxable parameter

Because `__args` is an `object[]`, Harmony 3 rejects it if the target method has any parameter that cannot be stored in an `object[]`, such as pointers, `ref struct` types (like `Span<T>` or `ReadOnlySpan<T>`), `TypedReference`, or `ArgIterator`.

```csharp
// Original: void Foo.Write(ReadOnlySpan<byte> data, int offset)

// Broken:
static void Prefix(object[] __args) { }

// Fixed: take only the parameters you need
static void Prefix(int offset) { }
```

---

<a id="hv3-b003"></a>
## HV3-B003: `___field` on a static method

When patching a static method, Harmony 2 blindly tried to read an instance field off the method's first argument, regardless of what type that argument actually was. Harmony 3 only allows this if the first argument is an instance of the field's declaring class, and rejects the patch otherwise.

```csharp
// Original: static int Clan.GetScore(Hero hero)   (first argument is Hero, not Clan)

// Broken: _score is an instance field on Clan
static void Prefix(int ____score) { }
```

Static fields still work as before. For instance fields, use `AccessTools.FieldRefAccess` on the object that actually owns the field:

```csharp
private static readonly AccessTools.FieldRef<Clan, int> ScoreRef =
    AccessTools.FieldRefAccess<Clan, int>("_score");

static void Prefix(Hero hero)
{
    var score = ScoreRef(hero.Clan);
}
```

---

<a id="hv3-c001"></a>
## HV3-C001: `ref object` on a value-type parameter

```csharp
// Original: void Hero.ChangeGold(int amount)
static void Prefix(ref object amount) { amount = 100; }
```

In Harmony 2, taking a value-type argument as `ref object` boxed the value and silently discarded any assignment you made to it. In Harmony 3, your assignment is unboxed and written back to the original argument.

That may be what you originally intended, but keep two things in mind:

- **Types must match exactly.** Harmony does not perform implicit numeric conversions when unboxing. For a `long` parameter, `amount = 100` will throw an `InvalidCastException`; assign `100L` instead.
- **Drop `ref` if you only read the value**, or switch to the concrete type altogether:

```csharp
static void Prefix(int amount) { }                      // Read only
static void Prefix(ref int amount) { amount = 100; }    // Read and write
```

---

<a id="hv3-c002"></a>
## HV3-C002: `AccessTools.IsNetCoreRuntime` / `IsNetFrameworkRuntime`

Harmony 3 determines these properties from the runtime's core library. On the **Xbox / Game Pass** build of Bannerlord (which runs on .NET), `AccessTools.IsNetCoreRuntime` changes from `false` in Harmony 2 to `true` in Harmony 3.

On the **Steam / GOG / Epic** builds (which run on .NET Framework), nothing changes, and this finding is only reported on Xbox / Game Pass.

Review the flagged code: if it branches on either property, the opposite branch will run on Xbox / Game Pass under Harmony 3. If you are trying to detect the game build or platform, query the game directly instead (for example, via `TaleWorlds.Library.ApplicationPlatform.CurrentPlatform`).

---

## What isn't checked

A few Harmony 3 differences are not covered by the compatibility scanner:

- **Transpilers:** Harmony 3 validates transpiled IL, just as Harmony 2 already does, so working transpilers should still pass validation. However, Harmony 3 reads method bodies slightly differently. If your transpiler relies on matching exact instruction sequences, test it once a Harmony 3 preview build is available.
- **Reverse patches:** Harmony 2 does not track reverse patches, so the scanner cannot inspect them.
- **`__args` values:** Harmony 3 populates `__args` with the current argument values, including modifications made by earlier patches. This fixes stale values in Harmony 2 and is not flagged.
