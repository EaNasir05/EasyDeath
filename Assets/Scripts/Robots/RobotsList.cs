using System;
using System.Collections.Generic;
using UnityEngine;
using NaughtyAttributes;

[CreateAssetMenu(fileName = "RobotsList", menuName = "Scriptable Objects/RobotsList")]
public class RobotsList : ScriptableObject
{
    public List<RobotProfile> robots;

    public RobotProfile GetProfile(RobotType type)
    {
        foreach (var profile in robots)
        {
            if (profile.type == type)
                return profile;
        }
        Debug.LogWarning($"[RobotsList] Nessun profilo implementato di tipo {type}");
        return null;
    }
}

[Serializable]
public class RobotProfile
{
    public RobotType type;
    public GameObject prefab;

    [Header("Statistics")]
    public float maxHitPoints = 100f;
    public float moveSpeed = 1.5f;
    public float damage = 50f;
    public float knockbackDistance = 0f;

    [Header("Common Abilities")]
    public bool canJump;
    public bool canAim;
    public bool canFly;
    [EnableIf("canJump"), AllowNesting] public float jumpLaunchMultiplier = 2f;
    [EnableIf("canJump"), AllowNesting] public float jumpLaunchDuration = 0.2f;
    [EnableIf("canJump"), AllowNesting] public float jumpMoveMultiplier = 0.5f;
    [EnableIf("canFly"), AllowNesting] public float flyHeight = 1.5f;
    [EnableIf("canFly"), AllowNesting] public float flyMinHeight = 0.5f;
    [EnableIf("canFly"), AllowNesting] public float flyMaxHeight = 4f;
    [EnableIf("canFly"), AllowNesting] public float flyClimbSpeed = 2f;

    [Header("Attacks")]
    public AttackKind attackKind = AttackKind.None;
    public float attackRange = 1.5f;
    [EnableIf("IsRangedAttack"), AllowNesting] public float windupTime = 0.1f;
    [EnableIf("HasActiveAttack"), AllowNesting] public float recoveryTime = 0.35f;
    [EnableIf("HasActiveAttack"), Range(0f, 1f), AllowNesting] public float windupMoveMultiplier = 1f;

    [Header("Burst Fire")]
    [EnableIf("attackKind", AttackKind.BurstRanged), AllowNesting] public float burstDuration = 1.5f;
    [EnableIf("attackKind", AttackKind.BurstRanged), AllowNesting] public float fireRate = 10f;
    [EnableIf("attackKind", AttackKind.BurstRanged), AllowNesting] public float spreadAngle = 0f;
    [EnableIf("attackKind", AttackKind.BurstRanged), Range(0f, 1f), AllowNesting] public float activeMoveMultiplier = 1f;
    [EnableIf("attackKind", AttackKind.BurstRanged), AllowNesting] public GameObject projectilePrefab;
    [EnableIf("attackKind", AttackKind.BurstRanged), AllowNesting] public float projectileSpeed = 25f;

    public bool IsRangedAttack() => attackKind == AttackKind.ChargedRanged || attackKind == AttackKind.BurstRanged;
    public bool HasActiveAttack() => attackKind != AttackKind.None;
}

public enum RobotType { Fighter, Sniper, Warrior, Gunner, Flying }

public enum AttackKind { None, MeleeSingle, MeleeArea, ChargedRanged, BurstRanged }