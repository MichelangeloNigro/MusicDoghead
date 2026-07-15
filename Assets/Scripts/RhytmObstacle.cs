using UnityEngine;

public class RhythmObstacle : MonoBehaviour
{
    [SerializeField]
    private RhythmEvent rhythmEvent;

    private float hitTime;
    private float travelTime;

    private Vector3 spawnPosition;
    private Vector3 hitPosition;

    private bool initialized;
    private bool resolved;
    private Quaternion uprightRotation;

    private static GUIStyle runtimeLabelStyle;
    private string runtimeDebugLabelOverride;
    private bool runtimeDebugLabelVisible = true;

    [Header("Approach Rotation")]
    public AnimationCurve rotationProgress = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

    [Header("Runtime Input Debug Label")]
    public bool showDebugInputLabel = true;
    public Vector2 runtimeInputLabelScreenOffset = Vector2.zero;
    [Min(8)] public int runtimeInputLabelFontSize = 18;

    public string Type => rhythmEvent?.type ?? string.Empty;
    public float HitTime => hitTime;
    public bool Resolved => resolved;
    public Vector3 HitPosition => hitPosition;
    public Vector3 SpawnPosition => spawnPosition;
    public bool Initialized => initialized;

    public void SetRuntimeDebugLabel(string label)
    {
        runtimeDebugLabelOverride = label;
    }

    public void SetRuntimeDebugLabelVisible(bool visible)
    {
        runtimeDebugLabelVisible = visible;
    }

    public void Initialize(
        RhythmEvent rhythmEvent,
        Vector3 spawnPosition,
        Vector3 hitPosition,
        float travelTime
    )
    {
        this.rhythmEvent = rhythmEvent;

        this.hitTime = rhythmEvent.time;
        this.travelTime = travelTime;
        this.spawnPosition = spawnPosition;
        this.hitPosition = hitPosition;

        transform.position = spawnPosition;
        uprightRotation = transform.rotation;
        if (rhythmEvent.rotateOnApproach)
            transform.rotation = uprightRotation * Quaternion.Euler(0f, 0f, rhythmEvent.spawnRotationDegrees);

        initialized = true;
        resolved = false;
    }

    public void UpdatePosition(float songTime)
    {
        if (!initialized)
            return;

        float spawnTime = hitTime - travelTime;
        float t = Mathf.InverseLerp(spawnTime, hitTime, songTime);

        transform.position = Vector3.LerpUnclamped(
            spawnPosition,
            hitPosition,
            t
        );

        if (rhythmEvent.rotateOnApproach)
        {
            float rotationT = rotationProgress.Evaluate(Mathf.Clamp01(t));
            Quaternion spawnRotation = uprightRotation * Quaternion.Euler(
                0f,
                0f,
                rhythmEvent.spawnRotationDegrees
            );
            transform.rotation = Quaternion.SlerpUnclamped(spawnRotation, uprightRotation, rotationT);
        }
    }

    public void Resolve()
    {
        resolved = true;
    }

    private void OnGUI()
    {
        if (!Application.isPlaying || !initialized || resolved)
            return;

        if (!RhythmDebugManager.RuntimeObstacleLabelsEnabled(showDebugInputLabel && runtimeDebugLabelVisible))
            return;

        Camera camera = RhythmDebugManager.LabelCamera != null
            ? RhythmDebugManager.LabelCamera
            : (Camera.main != null ? Camera.main : Camera.current);
        if (camera == null)
            return;

        Vector3 screenPosition = camera.WorldToScreenPoint(transform.position);
        if (screenPosition.z <= 0f)
            return;

        EnsureRuntimeLabelStyle(
            RhythmDebugManager.Instance != null ? RhythmDebugManager.ObstacleInputLabelFontSize : runtimeInputLabelFontSize,
            RhythmDebugManager.ObstacleInputLabelColor
        );

        string label = string.IsNullOrEmpty(runtimeDebugLabelOverride)
            ? GetRuntimeInputLabel(Type)
            : runtimeDebugLabelOverride;
        Vector2 totalOffset = runtimeInputLabelScreenOffset + RhythmDebugManager.ObstacleInputLabelOffset;
        Vector2 size = runtimeLabelStyle.CalcSize(new GUIContent(label));
        Rect labelRect = new Rect(
            screenPosition.x - size.x * 0.5f + totalOffset.x,
            Screen.height - screenPosition.y - size.y * 0.5f + totalOffset.y,
            size.x,
            size.y
        );

        GUI.Label(labelRect, label, runtimeLabelStyle);
    }

    private static void EnsureRuntimeLabelStyle(int fontSize, Color color)
    {
        if (runtimeLabelStyle == null)
        {
            runtimeLabelStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
        }

        runtimeLabelStyle.fontSize = Mathf.Max(8, fontSize);
        runtimeLabelStyle.normal.textColor = color;
    }

    private static string GetRuntimeInputLabel(string type)
    {
        switch (type)
        {
            case "A": return "A";
            case "B": return "B";
            case "UP": return "UP";
            case "DOWN": return "DOWN";
            case "A_B": return "A+B";
            case "A_UP": return "A+UP";
            case "A_DOWN": return "A+DOWN";
            case "B_UP": return "B+UP";
            case "B_DOWN": return "B+DOWN";
            default: return type;
        }
    }

    private void OnDrawGizmos()
    {
        if (!RhythmDebugManager.SceneGizmosEnabled(initialized))
            return;

        Gizmos.color = Color.gray;
        Gizmos.DrawLine(spawnPosition, hitPosition);

        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(hitPosition, 0.18f);

        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(transform.position, hitPosition);

        Gizmos.color = GetDebugColorForType(Type);
        Gizmos.DrawWireCube(transform.position, Vector3.one * 0.45f);
    }

    private Color GetDebugColorForType(string type)
    {
        switch (type)
        {
            case "A":
                return Color.blue;

            case "B":
                return Color.red;

            case "UP":
                return Color.green;

            case "DOWN":
                return Color.yellow;

            case "A_UP":
            case "A_DOWN":
            case "B_UP":
            case "B_DOWN":
            case "A_B":
                return Color.magenta;

            default:
                return Color.white;
        }
    }
}
