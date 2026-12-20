using System;
using System.Collections;
using UnityEngine;

public class MeleeAttackAnimation : MonoBehaviour
{
    private enum Phase { Idle, WaitingForEnable, Active, WaitingForEnd }

    [SerializeField] private Animator animator;
    [SerializeField] private string attackTrigger = "Attack";
    [Tooltip("Stato dell'Animator in cui tornare quando l'attacco viene interrotto dal codice (cambio robot, timeout). Vuoto = non forzare.")]
    [SerializeField] private string interruptState = "";
    [SerializeField] private float interruptBlendTime = 0.05f;

    [Header("Timeout di sicurezza")]
    [Tooltip("Tempo massimo tra l'inizio dell'attacco e l'evento DisableHitbox. Oltre, l'attacco viene annullato.")]
    [SerializeField] private float eventTimeout = 3f;
    [Tooltip("Tempo massimo tra DisableHitbox e l'evento EndAttack. Oltre, l'attacco viene considerato concluso.")]
    [SerializeField] private float endEventTimeout = 2f;

    [Header("Test without Animator")]
    [SerializeField] private float fallbackWindupTime = 0.1f;
    [SerializeField] private float fallbackActiveTime = 0.15f;
    [SerializeField] private float fallbackEndTime = 0.1f;

    public event Action HitboxEnabled;
    public event Action HitboxDisabled;
    public event Action AttackEnded;
    public event Action Aborted;

    public bool IsPlaying => phase != Phase.Idle;

    // Istante in cui è finito l'ultimo attacco (evento EndAttack). Il recovery parte da qui.
    public float LastAttackEndTime { get; private set; } = float.NegativeInfinity;

    // Stessa regola per PG e nemici: nessun attacco in corso e recovery trascorso dalla fine dell'ultimo.
    public bool CanAttack(float recoveryTime) => !IsPlaying && Time.time - LastAttackEndTime >= recoveryTime;

    private int attackHash;
    private int interruptStateHash;
    private Phase phase = Phase.Idle;
    private Coroutine timeoutRoutine;
    private Coroutine simulateRoutine;

    private bool UsesAnimator => animator != null && animator.runtimeAnimatorController != null;

    private void Awake()
    {
        if (animator == null) animator = GetComponent<Animator>();
        attackHash = Animator.StringToHash(attackTrigger);
        interruptStateHash = string.IsNullOrEmpty(interruptState) ? 0 : Animator.StringToHash(interruptState);
    }

    private void OnDisable()
    {
        StopRoutines();
        phase = Phase.Idle;
    }

    public void PlayAttack()
    {
        ResetAttack(false);
        phase = Phase.WaitingForEnable;

        if (UsesAnimator)
            animator.SetTrigger(attackHash);
        else
            simulateRoutine = StartCoroutine(SimulateRoutine());

        timeoutRoutine = StartCoroutine(HitboxTimeoutRoutine());
    }

    // Solo per il codice (cambio robot, morte...). Non va chiamato da un Animation Event.
    public void Cancel()
    {
        ResetAttack(true);
        LastAttackEndTime = float.NegativeInfinity;
    }

    // Animation Event: inizio dell'area di danno.
    public void EnableHitbox()
    {
        if (phase != Phase.WaitingForEnable) return;

        phase = Phase.Active;
        HitboxEnabled?.Invoke();
    }

    // Animation Event: fine dell'area di danno. L'attacco non è ancora finito: manca EndAttack.
    public void DisableHitbox()
    {
        if (phase != Phase.Active) return;

        phase = Phase.WaitingForEnd;
        StopTimeout();
        timeoutRoutine = StartCoroutine(EndTimeoutRoutine());

        HitboxDisabled?.Invoke();
    }

    // Animation Event: fine dell'animazione d'attacco. Da qui parte il recovery.
    // Eventi fuori sequenza vengono ignorati.
    public void EndAttack()
    {
        if (phase == Phase.Active) DisableHitbox();
        if (phase != Phase.WaitingForEnd) return;

        phase = Phase.Idle;
        LastAttackEndTime = Time.time;
        animator.ResetTrigger(attackHash);
        StopTimeout();

        AttackEnded?.Invoke();
    }

    private void ResetAttack(bool forceStop)
    {
        bool wasPlaying = phase != Phase.Idle;

        phase = Phase.Idle;
        StopRoutines();

        if (!UsesAnimator) return;

        animator.ResetTrigger(attackHash);

        if (forceStop && wasPlaying && interruptStateHash != 0)
            animator.CrossFadeInFixedTime(interruptStateHash, interruptBlendTime);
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
        ResetAttack(true);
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
}
