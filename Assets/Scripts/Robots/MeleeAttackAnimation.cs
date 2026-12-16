using System;
using System.Collections;
using UnityEngine;

public class MeleeAttackAnimation : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private string attackTrigger = "Attack";
    [Tooltip("Se gli eventi non arrivano entro questo tempo l'attacco viene annullato.")]
    [SerializeField] private float eventTimeout = 3f;

    [Header("Test without Animator")]
    [SerializeField] private float fallbackWindupTime = 0.1f;
    [SerializeField] private float fallbackActiveTime = 0.15f;

    public event Action HitboxEnabled;
    public event Action HitboxDisabled;
    public event Action Aborted;

    private int attackHash;
    private bool running;
    private Coroutine routine;

    private bool UsesAnimator => animator != null && animator.runtimeAnimatorController != null;

    private void Awake()
    {
        if (animator == null) animator = GetComponent<Animator>();
        attackHash = Animator.StringToHash(attackTrigger);
    }

    public void PlayAttack()
    {
        Cancel();
        running = true;

        if (UsesAnimator)
        {
            animator.SetTrigger(attackHash);
            routine = StartCoroutine(TimeoutRoutine());
        }
        else
        {
            routine = StartCoroutine(SimulateRoutine());
        }
    }

    public void Cancel()
    {
        running = false;

        if (routine != null) StopCoroutine(routine);
        routine = null;

        if (UsesAnimator) animator.ResetTrigger(attackHash);
    }

    public void EnableHitbox()
    {
        if (!running) return;
        HitboxEnabled?.Invoke();
    }

    public void DisableHitbox()
    {
        if (!running) return;

        running = false;
        if (routine != null) StopCoroutine(routine);
        routine = null;

        HitboxDisabled?.Invoke();
    }

    private IEnumerator TimeoutRoutine()
    {
        yield return new WaitForSeconds(eventTimeout);

        if (!running) yield break;

        Debug.LogWarning($"[MeleeAttackAnimation] Eventi EnableHitbox/DisableHitbox non ricevuti entro {eventTimeout}s: controlla le clip.", this);
        running = false;
        routine = null;
        Aborted?.Invoke();
    }

    private IEnumerator SimulateRoutine()
    {
        yield return new WaitForSeconds(fallbackWindupTime);
        EnableHitbox();

        yield return new WaitForSeconds(fallbackActiveTime);
        DisableHitbox();
    }
}
