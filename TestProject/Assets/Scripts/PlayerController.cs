using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// Movimento WASD relativo alla camera + salto con SPAZIO.
/// Ground-check via raycast. Funziona con Input System nuovo o legacy.
[RequireComponent(typeof(Rigidbody))]
public class PlayerController : MonoBehaviour
{
    [Tooltip("Velocità di movimento orizzontale (m/s)")]
    public float moveSpeed = 6f;

    [Tooltip("Forza dell'impulso di salto")]
    public float jumpForce = 7f;

    [Tooltip("Quanto in basso cercare il terreno per considerarsi 'a terra'")]
    public float groundCheckDistance = 0.35f;

    public LayerMask groundMask = ~0;

    [Tooltip("Camera di riferimento per la direzione. Se vuoto usa Camera.main")]
    public Transform cameraTransform;

    private Rigidbody _rb;
    private Collider _col;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _rb.useGravity = true;
        _rb.constraints = RigidbodyConstraints.FreezeRotation;
        _col = GetComponent<Collider>();
        if (cameraTransform == null && Camera.main != null)
            cameraTransform = Camera.main.transform;
    }

    private void Start()
    {
        Debug.Log("[PlayerController] Pronto - WASD per muoverti, SPAZIO per saltare.");
    }

    private void Update()
    {
        if (JumpPressedThisFrame() && IsGrounded())
            _rb.AddForce(Vector3.up * jumpForce, ForceMode.Impulse);
    }

    private void FixedUpdate()
    {
        Vector3 dir = CameraRelative(MoveInput());
        Vector3 v = _rb.linearVelocity;
        Vector3 target = dir * moveSpeed;
        _rb.linearVelocity = new Vector3(target.x, v.y, target.z);

        if (dir.sqrMagnitude > 0.001f)
            transform.forward = Vector3.Slerp(transform.forward, dir, 0.2f);
    }

    private Vector3 CameraRelative(Vector2 input)
    {
        Vector3 fwd = Vector3.forward, right = Vector3.right;
        if (cameraTransform != null)
        {
            fwd = cameraTransform.forward;
            right = cameraTransform.right;
        }
        fwd.y = 0f; right.y = 0f;
        fwd.Normalize(); right.Normalize();
        Vector3 d = right * input.x + fwd * input.y;
        return d.sqrMagnitude > 1f ? d.normalized : d;
    }

    private Vector2 MoveInput()
    {
        float x = 0f, y = 0f;
#if ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        if (k != null)
        {
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) x -= 1f;
            if (k.dKey.isPressed || k.rightArrowKey.isPressed) x += 1f;
            if (k.wKey.isPressed || k.upArrowKey.isPressed) y += 1f;
            if (k.sKey.isPressed || k.downArrowKey.isPressed) y -= 1f;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        x += Input.GetAxisRaw("Horizontal");
        y += Input.GetAxisRaw("Vertical");
#endif
        return new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f));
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
        Bounds b = _col != null ? _col.bounds : GetComponent<Collider>().bounds;
        Vector3 origin = new Vector3(b.center.x, b.min.y + 0.05f, b.center.z);
        return Physics.Raycast(origin, Vector3.down,
                               groundCheckDistance + 0.05f, groundMask,
                               QueryTriggerInteraction.Ignore);
    }
}
