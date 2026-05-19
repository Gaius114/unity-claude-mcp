using UnityEngine;

/// Vittoria al traguardo. Rileva il player per distanza in Update (robusto,
/// non dipende dalla fisica dei trigger) e mantiene anche OnTriggerEnter.
/// Feedback VISIBILE in-game: scritta a schermo + bandierina verde.
public class GoalTrigger : MonoBehaviour
{
    [Tooltip("Raggio entro cui il player vince (metri)")]
    public float winRadius = 3f;

    public string playerTag = "Player";

    private bool _won;
    private Transform _player;

    private void Awake()
    {
        var pc = FindFirstObjectByType<PlayerController>();
        if (pc != null) _player = pc.transform;
    }

    private void Update()
    {
        if (_won) return;
        if (_player == null)
        {
            var pc = FindFirstObjectByType<PlayerController>();
            if (pc != null) _player = pc.transform;
            else return;
        }
        if (Vector3.Distance(_player.position, transform.position) <= winRadius)
            Win();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (_won) return;
        if (other.GetComponentInParent<PlayerController>() != null
            || other.CompareTag(playerTag))
            Win();
    }

    private void Win()
    {
        if (_won) return;
        _won = true;
        Debug.Log("[GoalTrigger] HAI VINTO! Traguardo raggiunto.");

        var rend = GetComponent<Renderer>();
        if (rend != null) rend.material.color = Color.green;
    }

    private void OnGUI()
    {
        if (!_won) return;

        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = 52,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        style.normal.textColor = Color.yellow;

        var r = new Rect(0f, Screen.height * 0.35f, Screen.width, 90f);
        GUI.Label(r, "HAI VINTO!", style);
    }
}
