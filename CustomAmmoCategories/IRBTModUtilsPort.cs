// Copied from IRBTModUtils 2.0.0, Copyright (c) 2018 Gerrit Kitts, MIT License (see LICENSE-IRBTModUtils.txt).
// IRBTModUtils is not installed any more (IrianTech TKT-183). The namespace is unchanged, so the calling code is too.
// AttackImprovementMod and IrTechCore use this copy as well. There must be only ONE: IrTechCore pushes
// CAC_SPECIAL_HIT_TABLE on this stack and GenerateHitInfo.cs reads it.
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using BattleTech;
using Localize;
using UnityEngine;

namespace IRBTModUtils;

public static class StackDataHelper
{
  public static readonly string ABSTRACT_ACTOR_NAME = "AbstractActor";

  public static readonly string WEAPON_NAME = "Weapon";

  public static readonly string ATTACK_SEQUENCE_NAME = "attackSequence_id";

  public static readonly string MECH_DEF_NAME = "MechDef";

  private static ConcurrentDictionary<int, Dictionary<string, Stack<object>>> stack = new ConcurrentDictionary<int, Dictionary<string, Stack<object>>>();

  private static ConcurrentDictionary<int, Dictionary<string, int>> stackFlags = new ConcurrentDictionary<int, Dictionary<string, int>>();

  public static bool isFlagSet(this Thread thread, string flagName)
  {
    if (stackFlags.TryGetValue(thread.ManagedThreadId, out var value) && value.TryGetValue(flagName, out var value2))
    {
      return value2 > 0;
    }
    return false;
  }

  public static Dictionary<string, object> GetCurrentStack(this Thread thread)
  {
    Dictionary<string, object> dictionary = new Dictionary<string, object>();
    if (!stack.TryGetValue(thread.ManagedThreadId, out var value))
    {
      return dictionary;
    }
    foreach (KeyValuePair<string, Stack<object>> item in value)
    {
      if (item.Value.Count != 0)
      {
        dictionary.Add(item.Key, item.Value.Peek());
      }
    }
    return dictionary;
  }

  public static HashSet<string> GetCurrentFlags(this Thread thread)
  {
    HashSet<string> hashSet = new HashSet<string>();
    if (!stackFlags.TryGetValue(thread.ManagedThreadId, out var value))
    {
      return hashSet;
    }
    foreach (KeyValuePair<string, int> item in value)
    {
      if (item.Value > 0)
      {
        hashSet.Add(item.Key);
      }
    }
    return hashSet;
  }

  public static void SetFlag(this Thread thread, string flagName)
  {
    if (!stackFlags.TryGetValue(thread.ManagedThreadId, out var flags))
    {
      flags = new Dictionary<string, int>();
      stackFlags.AddOrUpdate(thread.ManagedThreadId, flags, (int k, Dictionary<string, int> v) => flags);
    }
    if (flags.TryGetValue(flagName, out var value))
    {
      flags[flagName] = value + 1;
    }
    else
    {
      flags.Add(flagName, 1);
    }
  }

  public static void ClearFlag(this Thread thread, string flagName)
  {
    if (!stackFlags.TryGetValue(thread.ManagedThreadId, out var flags))
    {
      flags = new Dictionary<string, int>();
      stackFlags.AddOrUpdate(thread.ManagedThreadId, flags, (int k, Dictionary<string, int> v) => flags);
    }
    if (flags.TryGetValue(flagName, out var value))
    {
      flags[flagName] = ((value > 1) ? (value - 1) : 0);
    }
    else
    {
      flags.Add(flagName, 0);
    }
  }

  public static void pushToStack<T>(this Thread thread, string name, T payload)
  {
    if (!stack.TryGetValue(thread.ManagedThreadId, out var thread_stack))
    {
      thread_stack = new Dictionary<string, Stack<object>>();
      stack.AddOrUpdate(thread.ManagedThreadId, thread_stack, (int k, Dictionary<string, Stack<object>> v) => thread_stack);
    }
    if (!thread_stack.TryGetValue(name, out var value))
    {
      value = new Stack<object>();
      thread_stack.Add(name, value);
    }
    value.Push(payload);
  }

  public static void popFromStack<T>(this Thread thread, string name)
  {
    if (!stack.TryGetValue(thread.ManagedThreadId, out var thread_stack))
    {
      thread_stack = new Dictionary<string, Stack<object>>();
      stack.AddOrUpdate(thread.ManagedThreadId, thread_stack, (int k, Dictionary<string, Stack<object>> v) => thread_stack);
    }
    if (!thread_stack.TryGetValue(name, out var value))
    {
      value = new Stack<object>();
      thread_stack.Add(name, value);
    }
    value.Pop();
  }

  public static T peekFromStack<T>(this Thread thread, string name)
  {
    if (!stack.TryGetValue(thread.ManagedThreadId, out var thread_stack))
    {
      thread_stack = new Dictionary<string, Stack<object>>();
      stack.AddOrUpdate(thread.ManagedThreadId, thread_stack, (int k, Dictionary<string, Stack<object>> v) => thread_stack);
    }
    if (!thread_stack.TryGetValue(name, out var value))
    {
      value = new Stack<object>();
      thread_stack.Add(name, value);
    }
    if (value.Count > 0)
    {
      return (T)value.Peek();
    }
    return default;
  }

  public static int currentAttackSequence(this Thread thread)
  {
    return thread.peekFromStack<int>(ATTACK_SEQUENCE_NAME);
  }

  public static Mech currentMech(this Thread thread)
  {
    return thread.peekFromStack<Mech>(ABSTRACT_ACTOR_NAME);
  }

  public static Weapon currentWeapon(this Thread thread)
  {
    return thread.peekFromStack<Weapon>(WEAPON_NAME);
  }

  public static MechDef currentMechDef(this Thread thread)
  {
    return thread.peekFromStack<MechDef>(MECH_DEF_NAME);
  }

  public static PilotableActorDef currentPilotableActorDef(this Thread thread)
  {
    return thread.peekFromStack<PilotableActorDef>(MECH_DEF_NAME);
  }

  public static AbstractActor currentActor(this Thread thread)
  {
    return thread.peekFromStack<AbstractActor>(ABSTRACT_ACTOR_NAME);
  }

  public static void pushAttackSequenceId(this Thread thread, int id)
  {
    thread.pushToStack(ATTACK_SEQUENCE_NAME, id);
  }

  public static void popAttackSequenceId(this Thread thread)
  {
    thread.popFromStack<int>(ATTACK_SEQUENCE_NAME);
  }

  public static void pushActor(this Thread thread, AbstractActor actor)
  {
    thread.pushToStack(ABSTRACT_ACTOR_NAME, actor);
  }

  public static void clearActor(this Thread thread)
  {
    thread.popFromStack<AbstractActor>(ABSTRACT_ACTOR_NAME);
  }

  public static void pushWeapon(this Thread thread, Weapon weapon)
  {
    thread.pushToStack(WEAPON_NAME, weapon);
  }

  public static void clearWeapon(this Thread thread)
  {
    thread.popFromStack<Weapon>(WEAPON_NAME);
  }

  public static void pushActorDef(this Thread thread, PilotableActorDef def)
  {
    thread.pushToStack(MECH_DEF_NAME, def);
  }

  public static void clearActorDef(this Thread thread)
  {
    thread.popFromStack<PilotableActorDef>(MECH_DEF_NAME);
  }
}

// Was implemented by CustomUnits only, so every 'is ICustomMech' check is false now.
public interface ICustomMech
{
  bool isSquad { get; }

  bool isVehicle { get; }

  bool isQuad { get; }

  bool isTurret { get; }

  string UnitTypeName { get; }

  ICombatant carrier { get; }

  bool isMountedExternal { get; }

  bool isTemporaryDead { get; }

  bool isReallyDead { get; }

  HashSet<ICombatant> attachedInternally { get; }

  HashSet<ICombatant> attachedExternally { get; }

  void setTemporaryDead(bool value);

  HashSet<ArmorLocation> GetDFASelfDamageLocations();

  HashSet<ArmorLocation> GetLandmineDamageArmorLocations();

  HashSet<ArmorLocation> GetBurnDamageArmorLocations();

  Dictionary<ArmorLocation, int> GetHitTable(AttackDirection from);

  Dictionary<int, float> GetAOESpreadArmorLocations();

  List<int> GetAOEPossibleHitLocations(Vector3 attackPos);

  Text GetLongArmorLocation(ArmorLocation location);

  ArmorLocation GetAdjacentLocations(ArmorLocation location);

  Dictionary<ArmorLocation, int> GetClusterTable(ArmorLocation originalLocation, Dictionary<ArmorLocation, int> hitTable);

  Dictionary<ArmorLocation, int> GetHitTableCluster(AttackDirection from, ArmorLocation originalLocation);

  void AddLinkedActor(AbstractActor actor, Vector3 relativePosition, bool keepPosition);
}

public static class ICustomMechDebug
{
  public static bool IS_DEAD_DEBUG;
}
