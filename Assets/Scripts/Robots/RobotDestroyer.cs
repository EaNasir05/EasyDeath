using UnityEngine;

public class RobotDestroyer : MonoBehaviour
{
    [SerializeField] private GameObject robotRoot;

    private void Awake()
    {
        if (robotRoot == null) robotRoot = transform.parent.gameObject;
    }

    public void Destroy()
    {
        Destroy(robotRoot);
    }
}
