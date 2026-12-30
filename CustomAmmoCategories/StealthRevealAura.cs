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
// IrianTech TKT-172: an aura that lowers GhostEffectStacks on enemies (Nyx ECM) reveals stealthed units.
// The live state reads that stat, so it needs no code. The targeting preview works out stealth charges from the ECM
// effects only and would still refuse direct fire, so such auras are subtracted here, at the previewed position.
using BattleTech;
using CustomAmmoCategoriesLog;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace CustAmmoCategoriesPatches {
  [HarmonyPatch(typeof(AbstractActor))]
  [HarmonyPatch("StealthPipsPreviewFromActorMovement")]
  [HarmonyPatch(MethodType.Normal)]
  [HarmonyPatch(new Type[] { typeof(AbstractActor), typeof(Vector3) })]
  public static class AbstractActor_StealthPipsPreview_RevealAuras {
    public static bool IsRevealAura(EffectData effect) {
      return effect != null && effect.effectType == EffectType.StatisticEffect
        && effect.targetingData.specialRules == AbilityDef.SpecialRules.Aura
        && effect.targetingData.effectTargetType == EffectTargetType.EnemiesWithinRange
        && effect.statisticData.statName == "GhostEffectStacks";
    }
    public static int Apply(int pips, IEnumerable<List<EffectData>> auras) {
      foreach (List<EffectData> effects in auras) {
        foreach (EffectData effect in effects) {
          if (IsRevealAura(effect)) { pips += int.Parse(effect.statisticData.modValue, CultureInfo.InvariantCulture); }
        }
      }
      return Mathf.Max(0, pips);
    }
    public static void Postfix(AbstractActor __instance, AbstractActor movingActor, Vector3 previewPos, ref int __result) {
      if (__result <= 0) { return; } // not stealthed: nothing to reveal
      try {
        __result = Apply(__result, __instance.AuraCache.PreviewAurasAffectingMe(movingActor, previewPos).Values);
      } catch (Exception e) {
        Log.M?.TWL(0, e.ToString(), true);
      }
    }
  }
}
