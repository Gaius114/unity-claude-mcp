using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// In Play mode: premi SPAZIO e il pupazzo salta.
/// Salta solo se è a terra (niente salti infiniti in aria).
/// Funziona sia con l'Input System nuovo che con l'Input Manager legacy.
[RequireComponent(typeof(Rigidbody))]
public class SnowmanJump : MonoBehaviour
{
    [Tooltip("Forza dell'impulso di salto")]
    public float jumpForce = 6.5f;

    [Tooltip("Quanto in basso cercare il terreno per considerarsi 'a terra'")]
    public float groundCheckDistance = 0.35f;

    public LayerMask groundMask = ~0;

    private Rigidbody _rb;
    private Collider _lowestCollider;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _rb.useGravity = true;
        // resta in piedi come una palla che non rotola
        _rb.constraints = RigidbodyConstraints.FreezeRotation;

        // il collider più in basso (la sfera del corpo) per il ground check
        float minY = float.MaxValue;
        foreach (var c in GetComponentsInChildren<Collider>())
        {
            if (c.bounds.min.y < minY) { minY = c.bounds.min.y; _lowestCollider = c; }
        }
    }

    private void Start()
    {
        Debug.Log("[SnowmanJump] Pronto — premi SPAZIO in Play mode per far saltare il pupazzo.");
    }

    private void Update()
    {
        if (JumpPressedThisFrame() && IsGrounded())
            _rb.AddForce(Vector3.up * jumpForce, ForceMode.Impulse);
    }

    private bool JumpPressedThisFrame()
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
            return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Space))
            return true;
#endif
        return false;
    }

    private bool IsGrounded()
    {
        Bounds b = _lowestCollider != null ? _lowestCollider.bounds
                                            : GetComponent<Collider>().bounds;
        Vector3 origin = new Vector3(b.center.x, b.min.y + 0.05f, b.center.z);
        return Physics.Raycast(origin, Vector3.down,
                               groundCheckDistance + 0.05f, groundMask,
                               QueryTriggerInteraction.Ignore);
    }
}
