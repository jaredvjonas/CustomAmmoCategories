// IrianTech TKT-163: chooses which 3D model each weapon uses on its mech, vehicle or turret, as CustomUnits did (HardpointCalculator).
// The base game looks for "chrPrfWeap_<unit>_..." with a case-sensitive match. Most community mechs name their models in lowercase,
// so nothing matched and it fell back to a wrong model (Gauss -> flamer, PPC -> laser) or the same model twice.
// WeaponModelMap.json (embedded) says which models may stand for which weapon: 1 = made for it, lower = less suitable.
using BattleTech;
using BattleTech.Data;
using CustomAmmoCategoriesLog;
using HarmonyLib;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace CustAmmoCategoriesPatches {
  public static class WeaponModelPicker {
    private const float EPSILON = 0.001f;

    public class Item {
      public object key;
      public string location;   // lowercase, as in the hardpoint def
      public string model;      // ComponentDef.PrefabIdentifier
      public float tonnage;
      public int size;
    }
    private class Candidate { public string name; public float weight; }
    private class Group {
      public int index;
      public string location;
      public string[] names;
      public Dictionary<string, Candidate> table;
    }

    // model type in the hardpoint def -> weapon model type -> weight
    private static Dictionary<string, Dictionary<string, float>> map;
    private static readonly ConditionalWeakTable<HardpointDataDef._WeaponHardpointData[], List<Group>> cache = new ConditionalWeakTable<HardpointDataDef._WeaponHardpointData[], List<Group>>();

    private static Dictionary<string, Dictionary<string, float>> LoadMap() {
      var result = new Dictionary<string, Dictionary<string, float>>();
      using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WeaponModelMap.json"))
      using (StreamReader reader = new StreamReader(stream)) {
        foreach (var weapon in JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, float>>>(reader.ReadToEnd())) {
          foreach (var candidate in weapon.Value) {
            if (!result.TryGetValue(candidate.Key, out var weapons)) { result.Add(candidate.Key, weapons = new Dictionary<string, float>()); }
            weapons[weapon.Key] = candidate.Value;
          }
        }
      }
      return result;
    }

    private static Dictionary<string, Candidate> BuildTable(string[] names, HashSet<string> excluded) {
      var table = new Dictionary<string, Candidate>();
      foreach (string name in names) {
        if (string.IsNullOrEmpty(name) || (excluded != null && excluded.Contains(name))) { continue; }
        string[] parts = name.Split('_'); // prefix, unit, location, model type, hardpoint
        if (parts.Length != 5) { continue; }
        string type = parts[3].ToLowerInvariant();
        if (table.TryGetValue(type, out var known)) {
          if (known.weight >= 1f) { continue; }
          known.weight = 1f;
          known.name = name;
        } else {
          table.Add(type, new Candidate() { name = name, weight = 1f });
        }
        if (!map.TryGetValue(type, out var weapons)) { continue; }
        foreach (var weapon in weapons) {
          if (!table.TryGetValue(weapon.Key, out var other)) {
            table.Add(weapon.Key, new Candidate() { name = name, weight = weapon.Value });
          } else if (weapon.Value > other.weight) {
            other.name = name;
            other.weight = weapon.Value;
          }
        }
      }
      return table;
    }

    private static List<Group> BuildGroups(HardpointDataDef._WeaponHardpointData[] hardpoints) {
      var groups = new List<Group>();
      foreach (var hardpoint in hardpoints) {
        if (hardpoint.weapons == null || hardpoint.location == null) { continue; }
        for (int i = 0; i < hardpoint.weapons.Length; ++i) {
          if (hardpoint.weapons[i] == null) { continue; }
          groups.Add(new Group() { index = i, location = hardpoint.location.ToLowerInvariant(), names = hardpoint.weapons[i], table = BuildTable(hardpoint.weapons[i], null) });
        }
      }
      return groups;
    }

    // Result: item key -> model name. Items without a suitable free model are left out.
    public static Dictionary<object, string> Pick(IEnumerable<Item> items, HardpointDataDef._WeaponHardpointData[] hardpoints) {
      var result = new Dictionary<object, string>();
      if (hardpoints == null) { return result; }
      if (map == null) { map = LoadMap(); }
      List<Group> allGroups = cache.GetValue(hardpoints, BuildGroups);
      var excluded = new HashSet<string>(); // every model that shares a mount with a used one
      foreach (var place in items.Where(x => !string.IsNullOrEmpty(x.model)).GroupBy(x => x.location)) {
        List<Item> left = place.ToList();
        while (left.Count > 0) {
          var groups = new List<KeyValuePair<Group, Dictionary<string, Candidate>>>();
          foreach (Group group in allGroups) {
            if (group.location != place.Key) { continue; }
            var table = group.names.Any(excluded.Contains) ? BuildTable(group.names, excluded) : group.table;
            if (table.Count > 0) { groups.Add(new KeyValuePair<Group, Dictionary<string, Candidate>>(group, table)); }
          }
          if (groups.Count == 0) { break; }
          Item best = null; string bestName = null; float bestWeight = 0f; int bestIndex = 0;
          foreach (Item item in left) {
            string type = item.model.ToLowerInvariant();
            foreach (var group in groups) {
              float weight = 0f; string name = null;
              if (group.Value.TryGetValue(type, out var candidate)) {
                // a model that is the only good one for this weapon goes first
                float others = 0f;
                foreach (var other in groups) {
                  if (other.Key != group.Key && other.Value.TryGetValue(type, out var alternative)) { others += alternative.weight; }
                }
                weight = candidate.weight / (others + 1f);
                name = candidate.name;
              }
              bool better;
              if (best == null) { better = true; }
              else if (weight - bestWeight > EPSILON) { better = true; }
              else if (bestWeight - weight >= EPSILON) { better = false; }
              else if (item.tonnage != best.tonnage) { better = item.tonnage > best.tonnage; }
              else if (item.size != best.size) { better = item.size > best.size; }
              else { better = group.Key.index < bestIndex; }
              if (better) { best = item; bestName = name; bestWeight = weight; bestIndex = group.Key.index; }
            }
          }
          left.Remove(best);
          if (bestWeight < EPSILON) { continue; }
          result[best.key] = bestName;
          foreach (Group group in allGroups) {
            if (Array.IndexOf(group.names, bestName) >= 0) { excluded.UnionWith(group.names); }
          }
        }
      }
      return result;
    }
  }

  // The base game asks for one component at a time, but a good choice needs all of them. The patches below say which unit
  // is being worked on; its models are then chosen together, the first time one is asked for.
  public class WeaponModelContext {
    [ThreadStatic] private static WeaponModelContext current;
    private readonly Func<IEnumerable<BaseComponentRef>> components;
    private readonly Func<BaseComponentRef, string> location;
    private readonly bool setAll;
    private WeaponModelContext outer;
    private HardpointDataDef hardpoints;
    private Dictionary<object, string> picked;

    private WeaponModelContext(Func<IEnumerable<BaseComponentRef>> components, Func<BaseComponentRef, string> location, bool setAll) {
      this.components = components;
      this.location = location;
      this.setAll = setAll;
    }
    // setAll: give every component its name at once, so that names kept from an earlier loadout can't clash with new ones
    public static WeaponModelContext Enter(Func<IEnumerable<BaseComponentRef>> components, Func<BaseComponentRef, string> location, bool setAll) {
      return current = new WeaponModelContext(components, location, setAll) { outer = current };
    }
    public static void Leave(WeaponModelContext context) {
      if (context != null) { current = context.outer; }
    }
    public static bool IsReady(BaseComponentRef component) {
      return component?.Def != null;
    }
    private static bool IsOwnModel(string model) {
      return model != null && (model.StartsWith("chrPrfWeap", StringComparison.OrdinalIgnoreCase) || model.StartsWith("chrPrfComp", StringComparison.OrdinalIgnoreCase));
    }
    private string NameFor(BaseComponentRef component) {
      if (IsOwnModel(component.Def.PrefabIdentifier)) { return component.Def.PrefabIdentifier; }
      return picked.TryGetValue(component, out string name) ? name : string.Empty;
    }
    private void PickAll(HardpointDataDef hardpointDataDef) {
      List<BaseComponentRef> all = components().Where(x => x != null).ToList();
      foreach (BaseComponentRef component in all) {
        if (component.Def == null && component.DataManager != null) { component.RefreshComponentDef(); }
      }
      all.RemoveAll(x => !IsReady(x));
      hardpoints = hardpointDataDef;
      picked = WeaponModelPicker.Pick(all.Select(x => new WeaponModelPicker.Item() {
        key = x, location = location(x), model = x.Def.PrefabIdentifier, tonnage = x.Def.Tonnage, size = x.Def.InventorySize
      }), hardpointDataDef.HardpointData);
      if (!setAll) { return; }
      foreach (BaseComponentRef component in all) {
        component.prefabName = MechHardpointRules_GetComponentPrefabName_Known.Check(NameFor(component), hardpointDataDef, component);
        component.hasPrefabName = true;
      }
    }
    public static bool TryGet(HardpointDataDef hardpointDataDef, BaseComponentRef component, List<string> used, out string name) {
      name = null;
      WeaponModelContext context = current;
      if (context == null || hardpointDataDef == null || !IsReady(component)) { return false; }
      if (context.picked == null) { context.PickAll(hardpointDataDef); }
      if (context.hardpoints != hardpointDataDef) { return false; }
      name = context.NameFor(component);
      if (used != null) {
        foreach (string taken in context.picked.Values) { if (!used.Contains(taken)) { used.Add(taken); } } // the rest gets blank covers
      }
      return true;
    }
  }

  [HarmonyPatch(typeof(MechHardpointRules))]
  [HarmonyPatch("GetComponentPrefabName")]
  [HarmonyPatch(MethodType.Normal)]
  public static class MechHardpointRules_GetComponentPrefabName_Pick {
    public static void Prefix(ref bool __runOriginal, HardpointDataDef hardpointDataDef, BaseComponentRef componentRef, ref List<string> usedPrefabNames, ref string __result) {
      if (__runOriginal == false) { return; }
      try {
        if (!WeaponModelContext.TryGet(hardpointDataDef, componentRef, usedPrefabNames, out string name)) { return; }
        __result = name;
        __runOriginal = false;
      } catch (Exception e) {
        Log.M?.TWL(0, $"Can't choose a model for {componentRef?.ComponentDefID} in {hardpointDataDef?.ID}. Leaving it to the base game. {e}");
      }
    }
  }

  [HarmonyPatch(typeof(ChassisDef))]
  [HarmonyPatch("RefreshInventory")]
  public static class ChassisDef_RefreshInventory_Models {
    public static void Prefix(ChassisDef __instance, out WeaponModelContext __state) {
      __state = WeaponModelContext.Enter(() => __instance.fixedEquipment, x => ((MechComponentRef)x).MountedLocation.ToString().ToLower(), true);
    }
    public static void Finalizer(WeaponModelContext __state) { WeaponModelContext.Leave(__state); }
  }

  [HarmonyPatch(typeof(MechDef))]
  [HarmonyPatch("RefreshInventory")]
  public static class MechDef_RefreshInventory_Models {
    public static void Prefix(MechDef __instance, out WeaponModelContext __state) {
      __state = WeaponModelContext.Enter(() => {
        foreach (MechComponentRef component in __instance.inventory) {
          if (component != null && component.DataManager == null) { component.DataManager = __instance.dataManager; }
        }
        return __instance.inventory;
      }, x => ((MechComponentRef)x).MountedLocation.ToString().ToLower(), true);
    }
    public static void Finalizer(WeaponModelContext __state) { WeaponModelContext.Leave(__state); }
  }

  [HarmonyPatch(typeof(MechRepresentationSimGame))]
  [HarmonyPatch("LoadWeapons")]
  public static class MechRepresentationSimGame_LoadWeapons_Models {
    public static void Prefix(MechRepresentationSimGame __instance, out WeaponModelContext __state) {
      __state = WeaponModelContext.Enter(() => __instance.mechDef.Inventory, x => ((MechComponentRef)x).MountedLocation.ToString().ToLower(), true);
    }
    public static void Finalizer(WeaponModelContext __state) { WeaponModelContext.Leave(__state); }
  }

  [HarmonyPatch(typeof(Mech))]
  [HarmonyPatch("InitGameRep")]
  [HarmonyPatch(new Type[] { typeof(UnityEngine.Transform) })]
  public static class Mech_InitGameRep_Models {
    public static void Prefix(Mech __instance, out WeaponModelContext __state) {
      __state = WeaponModelContext.Enter(() => __instance.allComponents.Select(x => x.baseComponentRef), x => ((MechComponentRef)x).MountedLocation.ToString().ToLower(), false);
    }
    public static void Finalizer(WeaponModelContext __state) { WeaponModelContext.Leave(__state); }
  }

  [HarmonyPatch(typeof(VehicleDef))]
  [HarmonyPatch("RequestInventoryPrefabs")]
  public static class VehicleDef_RequestInventoryPrefabs_Models {
    public static void Prefix(VehicleDef __instance, out WeaponModelContext __state) {
      __state = WeaponModelContext.Enter(() => __instance.inventory, x => ((VehicleComponentRef)x).MountedLocation.ToString().ToLower(), true);
    }
    public static void Finalizer(WeaponModelContext __state) { WeaponModelContext.Leave(__state); }
  }

  [HarmonyPatch(typeof(Vehicle))]
  [HarmonyPatch("InitGameRep")]
  [HarmonyPatch(new Type[] { typeof(UnityEngine.Transform) })]
  public static class Vehicle_InitGameRep_Models {
    public static void Prefix(Vehicle __instance, out WeaponModelContext __state) {
      __state = WeaponModelContext.Enter(() => __instance.allComponents.Select(x => x.baseComponentRef), x => ((VehicleComponentRef)x).MountedLocation.ToString().ToLower(), false);
    }
    public static void Finalizer(WeaponModelContext __state) { WeaponModelContext.Leave(__state); }
  }

  [HarmonyPatch(typeof(TurretDef))]
  [HarmonyPatch("RequestInventoryPrefabs")]
  public static class TurretDef_RequestInventoryPrefabs_Models {
    public static void Prefix(TurretDef __instance, out WeaponModelContext __state) {
      __state = WeaponModelContext.Enter(() => __instance.inventory, x => "turret", true);
    }
    public static void Finalizer(WeaponModelContext __state) { WeaponModelContext.Leave(__state); }
  }

  [HarmonyPatch(typeof(Turret))]
  [HarmonyPatch("InitGameRep")]
  [HarmonyPatch(new Type[] { typeof(UnityEngine.Transform) })]
  public static class Turret_InitGameRep_Models {
    public static void Prefix(Turret __instance, out WeaponModelContext __state) {
      __state = WeaponModelContext.Enter(() => __instance.allComponents.Select(x => x.baseComponentRef), x => "turret", false);
    }
    public static void Finalizer(WeaponModelContext __state) { WeaponModelContext.Leave(__state); }
  }
}
