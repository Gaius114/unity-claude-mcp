using UnityEngine;

/// Segue un target con smorzamento, mantenendo un offset fisso.
/// Se 'target' non è assegnato, lo risolve da solo cercando il PlayerController
/// in scena: così non serve assegnare reference dall'inspector.
public class CameraFollow : MonoBehaviour
{
    public Transform target;
    public Vector3 offset = new Vector3(0f, 6f, -9f);

    [Tooltip("Reattività dello smorzamento (più alto = più rigido)")]
    public float smooth = 8f;

    [Tooltip("Altezza del punto guardato sopra il target")]
    public float lookAtHeight = 1f;

    private void ResolveTarget()
    {
        if (target != null) return;
        var pc = FindFirstObjectByType<PlayerController>();
        if (pc != null) target = pc.transform;
    }

    private void Start()
    {
        ResolveTarget();
    }

    private void LateUpdate()
    {
        if (target == null)
        {
            ResolveTarget();
            if (target == null) return;
        }

        Vector3 desired = target.position + offset;
        float t = 1f - Mathf.Exp(-smooth * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, desired, t);
        transform.LookAt(target.position + Vector3.up * lookAtHeight);
    }
}
