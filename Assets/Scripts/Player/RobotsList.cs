using System;
using UnityEngine;
using NaughtyAttributes;

[CreateAssetMenu(fileName = "RobotsList", menuName = "Scriptable Objects/RobotsList")]
public class RobotsList : ScriptableObject
{
    public RobotProfile[] robots;

    public RobotProfile GetProfile(RobotType type)
    {
        foreach (var profile in robots)
        {
            if (profile.type == type)
                return profile;
        }
        return null;
    }
}

[Serializable]
public class RobotProfile
{
    public RobotType type;
    public GameObject prefab;

    [Header("Statistiche")]
    public float maxHitPoints = 100f;
    public float moveSpeed = 1.5f;
    public float damage = 50f;
    [EnableIf("CanKnockback")] public float knockbackDistance = 0f;

    [Header("Meccaniche speciali")]
    public bool canJump;
    public bool canAim;
    public bool canFly;
    [EnableIf("type", RobotType.Volante)] public float flyHeight = 1.5f;
    [EnableIf("type", RobotType.Volante)] public float flyMinHeight = 0.5f;
    [EnableIf("type", RobotType.Volante)] public float flyMaxHeight = 4f;
    [EnableIf("type", RobotType.Volante)] public float flyClimbSpeed = 2f;

    [Header("Attacco")]
    public AttackKind attackKind = AttackKind.None;
    public float attackRange = 1.5f;    // metri (raggio melee o gittata hitscan)
    [EnableIf("IsMeleeRobot")] public float attackAngle = 60f;     // ampiezza del cono melee, in gradi
    [DisableIf("type", RobotType.Carro)] public float windupTime = 0.1f;     // tempo prima dell'impatto (carica per il fuciliere)
    [DisableIf("type", RobotType.Carro)] public float recoveryTime = 0.35f;  // recupero (cooldown per i robot a distanza)
    [DisableIf("type", RobotType.Carro), Range(0f, 1f)] public float windupMoveMultiplier = 1f; // velocità durante windup/carica
    [EnableIf("IsRangedRobot")]
    [Tooltip("Robot a distanza: mentre carica/spara (senza mira) il corpo e i colpi seguono la direzione orizzontale della camera.")]
    public bool faceCameraWhileAttacking;

    [Header("Raffica (solo mitragliatore)")]
    [EnableIf("type", RobotType.Mitragliatore)] public float burstDuration = 1.5f;  // secondi di fuoco
    [EnableIf("type", RobotType.Mitragliatore)] public float fireRate = 10f;        // colpi al secondo
    [EnableIf("type", RobotType.Mitragliatore)] public float spreadAngle = 0f;      // ampiezza del cono di dispersione, in gradi
    [EnableIf("type", RobotType.Mitragliatore), Range(0f, 1f)] public float activeMoveMultiplier = 1f; // velocità mentre spara
    [EnableIf("type", RobotType.Mitragliatore)]
    [Tooltip("Opzionale: se vuoto viene creata una sfera semplice. Il Projectile viene aggiunto in automatico se manca.")]
    public GameObject projectilePrefab;
    [EnableIf("type", RobotType.Mitragliatore)] public float projectileSpeed = 25f; // m/s

    [Header("Movimento a veicolo (solo carro)")]
    [EnableIf("type", RobotType.Carro)] public MovementMode movementMode = MovementMode.Direct;
    [EnableIf("type", RobotType.Carro)] public float vehicleMinSpeed = 0.25f;       // velocità minima quando si preme avanti
    [EnableIf("type", RobotType.Carro)] public float vehicleAcceleration = 1.0f;    // m/s^2 (bassa = accelerazione lunga)
    [EnableIf("type", RobotType.Carro)] public float vehicleDeceleration = 1.0f;    // m/s^2 senza input
    [EnableIf("type", RobotType.Carro)] public float vehicleTurnRate = 120f;        // gradi/s: sterzo limitato
    [EnableIf("type", RobotType.Carro)] public float vehicleLateralGrip = 1.2f;     // m/s^2: più è basso più derapa
    [EnableIf("type", RobotType.Carro)]
    [Tooltip("Frazione di velocità persa per ogni grado di sterzata (0.002 = ~18% su 90°).")]
    public float vehicleTurnSpeedLoss = 0.002f;

    [Header("Investimento (solo carro)")]
    [EnableIf("type", RobotType.Carro)] public float ramHitInterval = 0.6f;         // secondi prima di poter danneggiare di nuovo lo stesso bersaglio
    [EnableIf("type", RobotType.Carro), Range(0f, 1f)] public float ramMinSpeedRatio = 0.15f; // sotto questa frazione della velocità massima non danneggia

    public bool IsMeleeRobot() => RobotTypeGroups.IsMelee(type);
    public bool IsRangedRobot() => RobotTypeGroups.IsRanged(type);
    public bool CanKnockback() => RobotTypeGroups.CanKnockback(type);
}

public static class RobotTypeGroups
{
    public static bool IsMelee(RobotType type) =>
        type == RobotType.Picchiatore || type == RobotType.Guerriero ||
        type == RobotType.Demolitore || type == RobotType.Volante;

    public static bool IsRanged(RobotType type) =>
        type == RobotType.Fuciliere || type == RobotType.Mitragliatore;

    public static bool CanJump(RobotType type) =>
        type == RobotType.Picchiatore || type == RobotType.Guerriero || type == RobotType.Demolitore;

    public static bool CanKnockback(RobotType type) =>
        type == RobotType.Carro || type == RobotType.Demolitore;
}

public enum RobotType { Picchiatore, Fuciliere, Guerriero, Mitragliatore, Carro, Demolitore, Volante }

public enum AttackKind { None, MeleeSingle, MeleeArea, ChargedRanged, BurstRanged, Ram }

public enum MovementMode { Direct, Vehicle }