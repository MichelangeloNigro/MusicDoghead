using UnityEngine;

public class RhythmObstacle : MonoBehaviour
{
    public RhythmEvent rhythmEvent;

    private float hitTime;
    private float travelTime;

    private Vector3 spawnPosition;
    private Vector3 hitPosition;

    private bool initialized;
    private bool resolved;

    public string Type => rhythmEvent != null ? rhythmEvent.type : "";
    public float HitTime => hitTime;
    public bool Resolved => resolved;
    public Vector3 HitPosition => hitPosition;
    public Vector3 SpawnPosition => spawnPosition;
    public bool Initialized => initialized;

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
    }

    public void Resolve()
    {
        resolved = true;
    }

    private void OnDrawGizmos()
    {
        if (!initialized)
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
                return Color.magenta;

            default:
                return Color.white;
        }
    }
}