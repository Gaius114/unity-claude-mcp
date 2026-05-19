using UnityEngine;

/// Traverse automatico della torretta: sweep oscillante sinistra/destra.
/// Va messo sull'oggetto "Turret" (il sub-root del carro): ruotando lui
/// ruotano tutti i figli (canna, mantelletto, cupola, ecc.).
public class TurretController : MonoBehaviour
{
    [Tooltip("Ampiezza dello sweep a sinistra/destra (gradi)")]
    public float sweepAngle = 70f;

    [Tooltip("Velocità dello sweep")]
    public float speed = 60f;

    private float _baseYaw;

    private void Start()
    {
        _baseYaw = transform.localEulerAngles.y;
    }

    private void Update()
    {
        float yaw = _baseYaw + sweepAngle * Mathf.Sin(Time.time * speed * Mathf.Deg2Rad);
        Vector3 e = transform.localEulerAngles;
        transform.localEulerAngles = new Vector3(e.x, yaw, e.z);
    }
}
