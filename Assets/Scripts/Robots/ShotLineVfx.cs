using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

[RequireComponent(typeof(LineRenderer))]
public class ShotLineVfx : MonoBehaviour
{
    [SerializeField] private Color color = new Color(1f, 0.15f, 0.1f, 0.9f);
    [SerializeField] private float chargeWidth = 0.03f;
    [SerializeField] private float fireWidth = 0.15f;
    [SerializeField] private float fireDuration = 0.12f;

    private LineRenderer line;
    private Coroutine hideRoutine;

    private LineRenderer Line
    {
        get
        {
            if (line == null) Setup();
            return line;
        }
    }

    public static ShotLineVfx CreateDefault(Transform parent)
    {
        GameObject lineObject = new GameObject("ShotLine");
        lineObject.transform.SetParent(parent, false);
        return lineObject.AddComponent<ShotLineVfx>();
    }

    private void Awake()
    {
        Setup();
    }

    private void OnDisable()
    {
        Hide();
    }

    public void Show(Vector3 origin, Vector3 end)
    {
        StopHide();
        Apply(origin, end, chargeWidth);
    }

    public void Fire(Vector3 origin, Vector3 end)
    {
        StopHide();
        Apply(origin, end, fireWidth);
        hideRoutine = StartCoroutine(HideAfter(fireDuration));
    }

    public void Hide()
    {
        StopHide();
        if (line != null) line.enabled = false;
    }

    private void Setup()
    {
        line = GetComponent<LineRenderer>();
        line.positionCount = 2;
        line.useWorldSpace = true;
        line.numCapVertices = 4;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.startColor = color;
        line.endColor = color;

        if (line.sharedMaterial == null)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null) line.material = new Material(shader);
        }

        line.enabled = false;
    }

    private void Apply(Vector3 origin, Vector3 end, float width)
    {
        LineRenderer target = Line;

        target.widthMultiplier = width;
        target.SetPosition(0, origin);
        target.SetPosition(1, end);
        target.enabled = true;
    }

    private void StopHide()
    {
        if (hideRoutine != null) StopCoroutine(hideRoutine);
        hideRoutine = null;
    }

    private IEnumerator HideAfter(float duration)
    {
        yield return new WaitForSeconds(duration);

        hideRoutine = null;
        Hide();
    }
}
