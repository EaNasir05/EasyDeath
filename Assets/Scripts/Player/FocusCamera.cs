using Unity.Cinemachine;
using UnityEngine;

public class AimCameraSwitcher : MonoBehaviour
{
    [SerializeField] private RobotPlayerController player;
    [SerializeField] private CinemachineCamera cinemachineCamera;
    [Tooltip("Opzionale: se assegnato, anche distanza e offset della spalla vengono interpolati.")]
    [SerializeField] private CinemachineThirdPersonFollow thirdPersonFollow;

    [Header("Valori in mira")]
    [SerializeField] private float aimFieldOfView = 35f;
    [SerializeField] private float aimCameraDistance = 2.5f;
    [SerializeField] private Vector3 aimShoulderOffset = new Vector3(0.6f, 0f, 0f);

    [Header("Transizione")]
    [SerializeField] private float transitionDuration = 0.25f;
    [SerializeField] private AnimationCurve easing = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    private float normalFieldOfView;
    private float normalCameraDistance;
    private Vector3 normalShoulderOffset;

    private bool aiming;
    private float blend;       // 0 = standard, 1 = mira
    private float lastApplied = -1f;

    private void Awake()
    {
        if (thirdPersonFollow == null) thirdPersonFollow = cinemachineCamera.GetComponent<CinemachineThirdPersonFollow>();

        // I valori "standard" sono quelli impostati nell'Inspector della CinemachineCamera.
        normalFieldOfView = cinemachineCamera.Lens.FieldOfView;
        if (thirdPersonFollow != null)
        {
            normalCameraDistance = thirdPersonFollow.CameraDistance;
            normalShoulderOffset = thirdPersonFollow.ShoulderOffset;
        }
    }

    private void OnEnable() => player.AimChanged += OnAimChanged;
    private void OnDisable() => player.AimChanged -= OnAimChanged;
    private void OnAimChanged(bool value) => aiming = value;

    private void Update()
    {
        float target = aiming ? 1f : 0f;
        blend = Mathf.MoveTowards(blend, target, Time.deltaTime / Mathf.Max(0.01f, transitionDuration));

        if (Mathf.Approximately(blend, lastApplied)) return; // niente da aggiornare a transizione finita
        lastApplied = blend;

        float t = easing.Evaluate(blend);

        // Lens è una struct: va copiata, modificata e riassegnata.
        LensSettings lens = cinemachineCamera.Lens;
        lens.FieldOfView = Mathf.Lerp(normalFieldOfView, aimFieldOfView, t);
        cinemachineCamera.Lens = lens;

        if (thirdPersonFollow != null)
        {
            thirdPersonFollow.CameraDistance = Mathf.Lerp(normalCameraDistance, aimCameraDistance, t);
            thirdPersonFollow.ShoulderOffset = Vector3.Lerp(normalShoulderOffset, aimShoulderOffset, t);
        }
    }
}
