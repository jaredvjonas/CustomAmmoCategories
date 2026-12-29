/*
 *  This file is part of CustomAmmoCategories.
 *  CustomAmmoCategories is free software: you can redistribute it and/or modify it under the terms of the
 *  GNU Lesser General Public License as published by the Free Software Foundation, either version 3 of the License,
 *  or (at your option) any later version. CustomAmmoCategories is distributed in the hope that it will be useful,
 *  but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
 *  See the GNU Lesser General Public License for more details.
 *  You should have received a copy of the GNU Lesser General Public License along with CustomAmmoCategories.
 *  If not, see <https://www.gnu.org/licenses/>.
 */
// IrianTech TKT-163: the few CustomUnits features ordinary mechs rely on, so CustomUnits can be uninstalled.
//  1. CustomParts.FiringArc in a chassisdef widens that mech's firing arc.
//  2. A weapon without a usable model gets an invisible stand-in. Without a WeaponRepresentation,
//     AttackDirector_OnAttackSequenceFire never completes the weapon and the attack hangs.
//  3. A weapon model listed in the manifest but absent from its (loaded) bundle does not block loading the mech.
//  4. Text interpolation survives an assembly whose types can't all be read (seen: System.Threading.Tasks.Extensions).
//  5. Choosing the right model for each weapon is in WeaponModelPicker.cs.
//  6. The game's shaders are loaded before any community model, which is pink without them.
// Everything here is harmless while CustomUnits is installed, so either mod set can be used.
using BattleTech;
using BattleTech.Assetbundles;
using BattleTech.Data;
using CustAmmoCategories;
using CustomAmmoCategoriesLog;
using HarmonyLib;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using UnityEngine;

namespace CustAmmoCategoriesPatches {
  public static class ChassisFiringArcs {
    private const float MIN_CUSTOM_ARC = 10f; // same cut-off as CustomUnits: 0 means "use the game constant"
    private static readonly Regex firingArcRegex = new Regex("\"FiringArc\"\\s*:\\s*([0-9]+(?:\\.[0-9]+)?)", RegexOptions.Compiled);
    private static readonly ConcurrentDictionary<string, float> arcs = new ConcurrentDictionary<string, float>();
    public static float Parse(string json) {
      if (string.IsNullOrEmpty(json)) { return 0f; }
      int start = json.IndexOf("\"CustomParts\"", StringComparison.Ordinal);
      if (start < 0) { return 0f; }
      Match match = firingArcRegex.Match(json, start);
      if (match.Success == false) { return 0f; }
      return float.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }
    public static void Register(string chassisId, float arc) {
      if (string.IsNullOrEmpty(chassisId)) { return; }
      if (arc > MIN_CUSTOM_ARC) { arcs[chassisId] = arc; } else { arcs.TryRemove(chassisId, out _); }
    }
    public static bool TryGet(string chassisId, out float arc) {
      arc = 0f;
      return string.IsNullOrEmpty(chassisId) == false && arcs.TryGetValue(chassisId, out arc);
    }
    public static bool IsCustom(float arc) { return arc > MIN_CUSTOM_ARC; }
  }

  [HarmonyPatch(typeof(ChassisDef))]
  [HarmonyPatch("FromJSON")]
  [HarmonyPatch(MethodType.Normal)]
  [HarmonyPatch(new Type[] { typeof(string) })]
  public static class ChassisDef_FromJSON_FiringArc {
    // First: CustomUnits' own prefix removes CustomParts from the json
    [HarmonyPriority(Priority.First)]
    public static void Prefix(string json, ref float __state) {
      __state = 0f;
      try { __state = ChassisFiringArcs.Parse(json); } catch (Exception e) { Log.M?.TWL(0, e.ToString(), true); }
    }
    public static void Postfix(ChassisDef __instance, float __state) {
      ChassisFiringArcs.Register(__instance?.Description?.Id, __state);
    }
  }

  [HarmonyPatch(typeof(AbstractActor))]
  [HarmonyPatch("InitEffectStats")]
  [HarmonyPatch(MethodType.Normal)]
  [HarmonyPatch(new Type[] { })]
  public static class AbstractActor_InitEffectStats_FiringArc {
    public static void Postfix(AbstractActor __instance) {
      if (__instance is Mech mech && ChassisFiringArcs.TryGet(mech.MechDef?.ChassisID, out float arc)) {
        mech.FiringArc(arc);
      }
    }
  }

  [HarmonyPatch(typeof(Mech))]
  [HarmonyPatch("IsTargetPositionInFiringArc")]
  [HarmonyPatch(MethodType.Normal)]
  [HarmonyPatch(new Type[] { typeof(ICombatant), typeof(Vector3), typeof(Quaternion), typeof(Vector3) })]
  public static class Mech_IsTargetPositionInFiringArc_Custom {
    public static void Postfix(Mech __instance, Vector3 attackPosition, Quaternion attackRotation, Vector3 targetPosition, ref bool __result) {
      if (__result) { return; }
      float arc = __instance.FiringArc();
      if (ChassisFiringArcs.IsCustom(arc) == false) { return; }
      float facing = PathingUtil.GetAngle(attackRotation * Vector3.forward);
      float toTarget = PathingUtil.GetAngle(targetPosition - attackPosition);
      __result = Mathf.Abs(Mathf.DeltaAngle(facing, toTarget)) < arc;
    }
  }

  // The base game throws when the chassis' hardpoint data has nothing to fall back to (IndexOutOfRange) or lists a badly named model (Format)
  [HarmonyPatch(typeof(MechHardpointRules))]
  [HarmonyPatch("GetWeaponPrefabName")]
  [HarmonyPatch(MethodType.Normal)]
  public static class MechHardpointRules_GetWeaponPrefabName_Safe {
    public static Exception Finalizer(Exception __exception, HardpointDataDef hardpointDataDef, BaseComponentRef componentRef, ref string __result) {
      if (__exception == null) { return null; }
      Log.M?.TWL(0, $"No weapon model for {componentRef?.ComponentDefID} in {hardpointDataDef?.ID}: {__exception.GetType().Name}. Using a stand-in");
      __result = string.Empty;
      return null;
    }
  }

  // A model unknown to the manifest can never load: report "no model" instead of making the mech wait for it
  [HarmonyPatch(typeof(MechHardpointRules))]
  [HarmonyPatch("GetComponentPrefabName")]
  [HarmonyPatch(MethodType.Normal)]
  public static class MechHardpointRules_GetComponentPrefabName_Known {
    [HarmonyPriority(Priority.First)]
    public static void Postfix(HardpointDataDef hardpointDataDef, BaseComponentRef componentRef, ref string __result) {
      __result = Check(__result, hardpointDataDef, componentRef);
    }
    public static string Check(string name, HardpointDataDef hardpointDataDef, BaseComponentRef componentRef) {
      if (string.IsNullOrEmpty(name)) { return name; }
      DataManager dataManager = componentRef?.DataManager ?? UnityGameInstance.BattleTechGame?.DataManager;
      if (dataManager?.ResourceLocator == null) { return name; }
      if (dataManager.ResourceLocator.EntryByID(name, BattleTechResourceType.Prefab) != null) { return name; }
      Log.M?.TWL(0, $"Model {name} for {componentRef?.ComponentDefID} in {hardpointDataDef?.ID} is not in the manifest");
      return string.Empty;
    }
  }

  [HarmonyPatch(typeof(DataManager))]
  [HarmonyPatch("Exists")]
  [HarmonyPatch(MethodType.Normal)]
  [HarmonyPatch(new Type[] { typeof(BattleTechResourceType), typeof(string) })]
  public static class DataManager_Exists_BundledPrefab {
    [HarmonyPriority(Priority.Last)]
    public static void Postfix(DataManager __instance, BattleTechResourceType resourceType, string id, ref bool __result) {
      if (__result || resourceType != BattleTechResourceType.Prefab || string.IsNullOrEmpty(id)) { return; }
      VersionManifestEntry entry = __instance.ResourceLocator?.EntryByID(id, resourceType);
      if (entry == null || entry.IsAssetBundled == false || __instance.AssetBundleManager == null) { return; }
      // PooledInstantiate takes it from the loaded bundle on demand; if it is not in there, the stand-in below is used
      __result = __instance.AssetBundleManager.IsBundleLoaded(entry.AssetBundleName);
    }
  }

  [HarmonyPatch(typeof(Weapon))]
  [HarmonyPatch("InitGameRep")]
  [HarmonyPatch(MethodType.Normal)]
  [HarmonyPatch(new Type[] { typeof(string), typeof(Transform), typeof(string) })]
  public static class Weapon_InitGameRep_StandIn {
    public const string StandInName = "fake_weapon_prefab";
    [HarmonyPriority(Priority.Last)]
    public static void Prefix(ref bool __runOriginal, Weapon __instance, string prefabName, Transform parentBone, string parentDisplayName) {
      if (__runOriginal == false) { return; }
      GameObject model = null;
      if (string.IsNullOrEmpty(prefabName) == false && prefabName != StandInName) {
        model = __instance.parent.Combat.DataManager.PooledInstantiate(prefabName, BattleTechResourceType.Prefab);
      }
      if (model == null) {
        Log.Combat?.TWL(0, $"Weapon {__instance.defId} on {parentDisplayName} has no model ('{prefabName}'). Using a stand-in");
        model = new GameObject(StandInName);
      }
      WeaponRepresentation representation = model.GetComponent<WeaponRepresentation>();
      if (representation == null) {
        representation = model.AddComponent<WeaponRepresentation>();
        representation.vfxTransforms = new Transform[] { model.transform };
        if (representation.renderers == null) { representation.renderers = new List<Renderer>(); } // OnDestroy needs it
      }
      __instance.componentRep = representation;
      representation.Init(__instance, parentBone, true, parentDisplayName, __instance.Location);
      __runOriginal = false;
    }
  }

  // Mech.InitGameRep skips weapons without a model name entirely (vehicles and turrets do not)
  [HarmonyPatch(typeof(Mech))]
  [HarmonyPatch("InitGameRep")]
  [HarmonyPatch(MethodType.Normal)]
  [HarmonyPatch(new Type[] { typeof(Transform) })]
  public static class Mech_InitGameRep_StandIn {
    public static void Postfix(Mech __instance) {
      if (__instance.GameRep == null) { return; }
      foreach (MechComponent component in __instance.allComponents) {
        if (!(component is Weapon weapon) || weapon.weaponRep != null || weapon.mechComponentRef == null) { continue; }
        try {
          weapon.InitGameRep(Weapon_InitGameRep_StandIn.StandInName, __instance.GetAttachTransform(weapon.mechComponentRef.MountedLocation), __instance.LogDisplayName);
          if (weapon.weaponRep != null) { __instance.GameRep.weaponReps.Add(weapon.weaponRep); }
        } catch (Exception e) {
          Log.Combat?.TWL(0, e.ToString(), true);
        }
      }
    }
  }

  // Community bundles use materials from the game's "shaders" bundle, but the game only knows the dependencies of its own bundles.
  // Loaded without it, their materials stay pink for good. CustomUnits avoided that by requesting a stock Atlas with every mech.
  [HarmonyPatch(typeof(AssetBundleManager))]
  [HarmonyPatch("GenerateWebRequest")]
  public static class AssetBundleManager_GenerateWebRequest_Shaders {
    public const string Shaders = "shaders";
    public static void Prefix(AssetBundleManager __instance, string assetBundleName) {
      if (assetBundleName == Shaders || __instance.manifest == null) { return; } // no manifest yet: the request is queued and comes back here
      if (__instance.loadedBundles.ContainsKey(Shaders) || __instance.loadOperations.ContainsKey(Shaders)) { return; }
      if (Array.IndexOf(__instance.manifest.GetAllAssetBundles(), assetBundleName) >= 0) { return; }
      Log.M?.TWL(0, $"Loading the game's shaders before {assetBundleName}");
      __instance.GenerateWebRequest(Shaders, __instance.resourceLocator.EntryByID(Shaders, BattleTechResourceType.AssetBundle));
    }
  }

  // Bundles are read one at a time, in no guaranteed order: shaders go first
  [HarmonyPatch(typeof(AssetBundleManager))]
  [HarmonyPatch("Update")]
  public static class AssetBundleManager_Update_ShadersFirst {
    public static void Prefix(AssetBundleManager __instance) {
      if (__instance.currentLoadOperation != null) { return; }
      if (__instance.loadOperations.TryGetValue(AssetBundleManager_GenerateWebRequest_Shaders.Shaders, out AssetBundleLoadOperation shaders)) { __instance.currentLoadOperation = shaders; }
    }
  }

  // The base game sets Pathing.PathingCaps only in ResetPathGrid. When the map changes near a unit that has not pathed yet, it is
  // still null and the recalculation throws ("RecomputePathing failed" in the log).
  [HarmonyPatch(typeof(Pathing))]
  [HarmonyPatch("ResetPathGridIfTouching")]
  [HarmonyPatch(MethodType.Normal)]
  [HarmonyPatch(new Type[] { typeof(List<Rect>), typeof(Vector3), typeof(float), typeof(AbstractActor) })]
  public static class Pathing_ResetPathGridIfTouching_Caps {
    public static void Prefix(Pathing __instance, AbstractActor actor) {
      if (__instance.PathingCaps == null && actor != null) { __instance.PathingCaps = actor.PathingCaps; }
    }
  }

  // Goes with the patch above: such a recalculation also queues the unit's paths, but only ResetPathGrid sets their OwningActor.
  // removeDeadPaths then throws every frame, no path is ever built and the enemy turn never ends. The unit queues its paths
  // again, with an owner, when it is activated.
  [HarmonyPatch(typeof(PathingManager))]
  [HarmonyPatch("removeDeadPaths")]
  [HarmonyPatch(MethodType.Normal)]
  [HarmonyPatch(new Type[] { })]
  public static class PathingManager_removeDeadPaths_NoOwner {
    public static void Prefix(PathingManager __instance) {
      __instance.BlockingPaths.RemoveAll(path => path?.OwningActor == null);
      __instance.PathsToBuild.RemoveAll(path => path?.OwningActor == null);
    }
  }

  // Same as the base game's method, but an assembly whose types can't all be read is skipped instead of throwing
  [HarmonyPatch(typeof(global::Utilities))]
  [HarmonyPatch("BuildExtensionMethodCacheForType")]
  [HarmonyPatch(MethodType.Normal)]
  public static class Utilities_BuildExtensionMethodCacheForType_Safe {
    public static void Prefix(ref bool __runOriginal, Type type) {
      if (__runOriginal == false) { return; }
      __runOriginal = false;
      if (global::Utilities.extensionMethodsCache.ContainsKey(type)) { return; }
      List<MethodInfo> methods = new List<MethodInfo>();
      foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) {
        try {
          foreach (Type candidate in assembly.GetTypes()) {
            if (candidate.IsSealed == false || candidate.IsGenericType || candidate.IsNested) { continue; }
            foreach (MethodInfo method in candidate.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)) {
              if (method.IsDefined(typeof(ExtensionAttribute), false) && method.GetParameters()[0].ParameterType == type) { methods.Add(method); }
            }
          }
        } catch (Exception e) {
          Log.M?.TWL(0, $"Skipping {assembly.FullName} while looking for extension methods: {e.GetType().Name}");
        }
      }
      global::Utilities.extensionMethodsCache[type] = methods;
    }
  }
}
