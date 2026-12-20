using System;
using UnityEngine;
using UnityEngine.InputSystem;

public class InputHandler : MonoBehaviour
{
    public Action<Vector2> OnMoveInput;
    public Action<Vector2> OnLookInput;
    public Action OnAttackInput;
    public Action<bool> OnJumpInput;
    public Action<bool> OnAimInput;
    public Action<bool> OnCrouchInput;

    public void OnMove(InputValue input)
    {
        OnMoveInput?.Invoke(input.Get<Vector2>());
    }

    public void OnLook(InputValue input)
    {
        OnLookInput?.Invoke(input.Get<Vector2>());
    }

    public void OnAttack(InputValue input)
    {
        if (input.isPressed)
            OnAttackInput?.Invoke();
    }

    public void OnCrouch(InputValue input)
    {
        OnCrouchInput?.Invoke(input.isPressed);
    }

    public void OnJump(InputValue input)
    {
        OnJumpInput?.Invoke(input.isPressed);
    }

    public void OnAim(InputValue input)
    {
        OnAimInput?.Invoke(input.isPressed);
    }
}