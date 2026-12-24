using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Serialization;

public class MeleeAttackAnimation : MonoBehaviour
{
    private enum Phase { Idle, WaitingForEnable, Active, WaitingForEnd }

    [SerializeField] private Animator animator;
    [SerializeField] private string attackTrigger = "Attack";
    [FormerlySerializedAs("interruptState")]
    [SerializeField] private string returnState = "";
    [SerializeField] private float returnBlendTime = 0.05f;

    [Header("Timeout di sicurezza")]
    [SerializeField] private float eventTimeout = 3f;
    [SerializeField] private float endEventTimeout = 2f;

    [Header("Test without Animator")]
    [SerializeField] private float fallbackWindupTime = 0.1f;
    [SerializeField] private float fallbackActiveTime = 0.15f;
    [SerializeField] private float fallbackEndTime = 0.1f;

    [Header("Debug")]
    [Tooltip("Scrive in console ogni PlayAttack e ogni evento ricevuto, con la fase in cui arriva.")]
    [SerializeField] private bool logEvents;

    public event Action HitboxEnabled;
    public event Action HitboxDisabled;
    public event Action AttackEnded;
    public event Action Aborted;

    public bool IsPlaying => phase != Phase.Idle;
    public float LastAttackEndTime { get; private set; } = float.NegativeInfinity;
    public bool CanAttack(float recoveryTime) => !IsPlaying && Time.time - LastAttackEndTime >= recoveryTime;

    private int attackHash;
    private int returnStateHash;
    private Phase phase = Phase.Idle;
    private Coroutine timeoutRoutine;
    private Coroutine simulateRoutine;

    private bool UsesAnimator => animator != null && animator.runtimeAnimatorController != null;

    private void Awake()
    {
        if (animator == null) animator = GetComponent<Animator>();
        attackHash = Animator.StringToHash(attackTrigger);
        returnStateHash = string.IsNullOrEmpty(returnState) ? 0 : Animator.StringToHash(returnState);
    }

    private void OnDisable()
    {
        StopRoutines();
        phase = Phase.Idle;
    }

    public void PlayAttack()
    {
        Log("PlayAttack");

        ResetAttack(false, false);
        phase = Phase.WaitingForEnable;

        if (UsesAnimator)
            animator.SetTrigger(attackHash);
        else
            simulateRoutine = StartCoroutine(SimulateRoutine());

        timeoutRoutine = StartCoroutine(HitboxTimeoutRoutine());
    }

    public void Cancel()
    {
        Log("Cancel");

        ResetAttack(true, true);
        LastAttackEndTime = float.NegativeInfinity;
    }

    public void EnableHitbox()
    {
        if (phase != Phase.WaitingForEnable)
        {
            Log($"EnableHitbox ignorato (fase {phase})");
            return;
        }

        Log("EnableHitbox");
        phase = Phase.Active;
        HitboxEnabled?.Invoke();

        //FEEDBACK COLPO MELEE
    }

    public void DisableHitbox()
    {
        if (phase != Phase.Active)
        {
            Log($"DisableHitbox ignorato (fase {phase})");
            return;
        }

        Log("DisableHitbox");
        phase = Phase.WaitingForEnd;
        StopTimeout();
        timeoutRoutine = StartCoroutine(EndTimeoutRoutine());

        if (UsesAnimator) animator.ResetTrigger(attackHash);

        HitboxDisabled?.Invoke();
    }

    public void EndAttack()
    {
        if (phase == Phase.Active) DisableHitbox();

        if (phase != Phase.WaitingForEnd)
        {
            Log($"EndAttack ignorato (fase {phase})");
            return;
        }

        Log("EndAttack");
        phase = Phase.Idle;
        LastAttackEndTime = Time.time;
        StopTimeout();
        StopAnimation(true);

        AttackEnded?.Invoke();
    }

    private void ResetAttack(bool forceStop, bool onlyIfPlaying)
    {
        bool wasPlaying = phase != Phase.Idle;

        phase = Phase.Idle;
        StopRoutines();

        StopAnimation(forceStop && (!onlyIfPlaying || wasPlaying));
    }

    private void StopAnimation(bool returnToState)
    {
        if (!UsesAnimator) return;

        animator.ResetTrigger(attackHash);

        if (returnToState && returnStateHash != 0)
            animator.CrossFadeInFixedTime(returnStateHash, returnBlendTime);
    }

    private void StopTimeout()
    {
        if (timeoutRoutine != null) StopCoroutine(timeoutRoutine);
        timeoutRoutine = null;
    }

    private void StopRoutines()
    {
        StopTimeout();

        if (simulateRoutine != null) StopCoroutine(simulateRoutine);
        simulateRoutine = null;
    }

    private IEnumerator HitboxTimeoutRoutine()
    {
        yield return new WaitForSeconds(eventTimeout);

        if (phase != Phase.WaitingForEnable && phase != Phase.Active) yield break;

        Debug.LogWarning($"[MeleeAttackAnimation] Eventi EnableHitbox/DisableHitbox non ricevuti entro {eventTimeout}s (fase: {phase}): controlla le clip.", this);

        timeoutRoutine = null;
        ResetAttack(true, false);
        LastAttackEndTime = Time.time;

        Aborted?.Invoke();
    }

    private IEnumerator EndTimeoutRoutine()
    {
        yield return new WaitForSeconds(endEventTimeout);

        if (phase != Phase.WaitingForEnd) yield break;

        Debug.LogWarning($"[MeleeAttackAnimation] Evento EndAttack non ricevuto entro {endEventTimeout}s: considero concluso l'attacco.", this);

        timeoutRoutine = null;
        phase = Phase.Idle;
        LastAttackEndTime = Time.time;
        StopAnimation(true);

        AttackEnded?.Invoke();
    }

    private IEnumerator SimulateRoutine()
    {
        yield return new WaitForSeconds(fallbackWindupTime);
        EnableHitbox();

        yield return new WaitForSeconds(fallbackActiveTime);
        DisableHitbox();

        yield return new WaitForSeconds(fallbackEndTime);
        EndAttack();
    }

    private void Log(string message)
    {
        if (logEvents)
            Debug.Log($"[MeleeAttackAnimation] {name}: {message} (t={Time.time:F2})", this);
    }
}
