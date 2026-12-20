using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Serialization;

public class MeleeAttackAnimation : MonoBehaviour
{
    private enum Phase { Idle, WaitingForEnable, Active, WaitingForEnd }

    [SerializeField] private Animator animator;
    [SerializeField] private string attackTrigger = "Attack";
    [Tooltip("Nome dello stato dell'Animator (Idle o Locomotion) in cui tornare a fine attacco e quando l'attacco viene interrotto. " +
             "Garantisce che l'animazione d'attacco si fermi anche se le transizioni dell'Animator la fanno ripartire. Vuoto = solo reset del trigger.")]
    [FormerlySerializedAs("interruptState")]
    [SerializeField] private string returnState = "";
    [SerializeField] private float returnBlendTime = 0.05f;

    [Header("Timeout di sicurezza")]
    [Tooltip("Tempo massimo tra l'inizio dell'attacco e l'evento DisableHitbox. Oltre, l'attacco viene annullato.")]
    [SerializeField] private float eventTimeout = 3f;
    [Tooltip("Tempo massimo tra DisableHitbox e l'evento EndAttack. Oltre, l'attacco viene considerato concluso.")]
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

    // Istante in cui è finito l'ultimo attacco (evento EndAttack). Il recovery parte da qui.
    public float LastAttackEndTime { get; private set; } = float.NegativeInfinity;

    // Stessa regola per PG e nemici: nessun attacco in corso e recovery trascorso dalla fine dell'ultimo.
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

    // Solo per il codice (cambio robot, morte...). Non va chiamato da un Animation Event.
    public void Cancel()
    {
        Log("Cancel");

        ResetAttack(true, true);
        LastAttackEndTime = float.NegativeInfinity;
    }

    // Animation Event: inizio dell'area di danno.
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
    }

    // Animation Event: fine dell'area di danno. L'attacco non è ancora finito: manca EndAttack.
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

        // Il trigger è già stato consumato: se è rimasto impostato farebbe ripartire l'attacco.
        if (UsesAnimator) animator.ResetTrigger(attackHash);

        HitboxDisabled?.Invoke();
    }

    // Animation Event: fine dell'animazione d'attacco. Da qui parte il recovery.
    // Eventi fuori sequenza vengono ignorati.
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

    // Azzera sempre il trigger; se richiesto riporta l'Animator allo stato di ritorno,
    // così l'animazione d'attacco si ferma qualunque siano le sue transizioni.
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
