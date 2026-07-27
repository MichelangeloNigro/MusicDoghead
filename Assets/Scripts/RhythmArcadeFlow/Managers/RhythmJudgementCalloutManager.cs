using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
public sealed class RhythmJudgementCalloutManager : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Score source that raises judgement events. RhythmArcadeFlow supplies its score system when this is empty.")]
    [SerializeField] private RhythmScoreSystem scoreSystem;
    [Tooltip("Gameplay character renderer used as the fallback callout origin.")]
    [SerializeField] private SpriteRenderer characterRenderer;
    [Tooltip("Character presentation used when no renderer transform is available.")]
    [SerializeField] private RhythmCharacterPresentation characterPresentation;
    [Tooltip("Gameplay controller used only for its hit point as a final fallback.")]
    [SerializeField] private RhythmGameController gameController;

    [Header("Spawn / Anchor")]
    [Tooltip("Enable PERFECT, GOOD, BAD, and MISS world-space callouts.")]
    [SerializeField] private bool enableCallouts = true;
    [Tooltip("Optional muzzle or mouth anchor. When empty, the gameplay character root is used.")]
    [SerializeField] private Transform calloutAnchor;
    [Tooltip("Spawn offset in the selected anchor or character root's local space.")]
    [SerializeField] private Vector3 localOffset = new(1.2f, 0.2f, 0f);

    [Header("Motion")]
    [Tooltip("Main travel direction in the selected anchor or character root's local space.")]
    [SerializeField] private Vector3 coneDirection = new(0.35f, 1f, 0f);
    [Tooltip("Full width of the randomized travel cone, in degrees.")]
    [SerializeField, Range(0f, 180f)] private float coneAngle = 24f;
    [Tooltip("World-space distance travelled over the callout lifetime.")]
    [SerializeField, Min(0f)] private float moveDistance = 1.25f;

    [Header("Text Style")]
    [Tooltip("TextMeshPro world-space font size.")]
    [SerializeField, Min(1f)] private float fontSize = 3.5f;
    [Tooltip("Initial scale multiplier that eases back to normal.")]
    [SerializeField, Min(1f)] private float scalePunch = 1.15f;

    [Header("Lifetime / Limits")]
    [Tooltip("Seconds before a callout finishes moving and fading.")]
    [SerializeField, Min(0.1f)] private float duration = 0.45f;
    [Tooltip("Maximum simultaneous callouts. The oldest is removed when the limit is reached.")]
    [SerializeField, Range(1, 32)] private int maxActive = 8;

    [Header("Debug Gizmos")]
    [Tooltip("Draw the configured origin, direction, and cone in the Scene view.")]
    [FormerlySerializedAs("showDebugGizmos")]
    [SerializeField] private bool judgementCalloutDebugGizmos;
    [Tooltip("Log the resolved anchor, origin, direction, and fallback position for each callout.")]
    [SerializeField] private bool judgementCalloutDebugLogging;

    private readonly List<TextMeshPro> activeCallouts = new();
    private bool subscribed;
    private bool hasRuntimeSpawnPose;
    private Vector3 lastRuntimeSpawnOrigin;
    private Vector3 lastRuntimeTravelDirection;

    private enum CalloutSpawnSource
    {
        Anchor,
        CharacterRoot,
        FallbackHitPoint
    }

    public void ConfigureRuntimeReferences(
        RhythmScoreSystem score,
        SpriteRenderer renderer,
        RhythmCharacterPresentation presentation,
        RhythmGameController controller)
    {
        if (scoreSystem == null) scoreSystem = score;
        if (characterRenderer == null) characterRenderer = renderer;
        if (characterPresentation == null) characterPresentation = presentation;
        if (gameController == null) gameController = controller;
    }

    public void Subscribe()
    {
        if (subscribed || scoreSystem == null)
            return;
        scoreSystem.OnJudgementResolved += HandleJudgement;
        subscribed = true;
    }

    public void Unsubscribe()
    {
        if (subscribed && scoreSystem != null)
            scoreSystem.OnJudgementResolved -= HandleJudgement;
        subscribed = false;
        ClearActiveCallouts();
    }

    public void ShowCallout(RhythmJudgement judgement)
    {
        HandleJudgement(judgement, string.Empty);
    }

    private void OnEnable()
    {
        Subscribe();
    }

    private void OnDisable()
    {
        Unsubscribe();
    }

    private void HandleJudgement(RhythmJudgement judgement, string _)
    {
        if (!enableCallouts || !isActiveAndEnabled)
            return;

        while (activeCallouts.Count >= Mathf.Max(1, maxActive))
        {
            TextMeshPro oldest = activeCallouts[0];
            activeCallouts.RemoveAt(0);
            if (oldest != null) Destroy(oldest.gameObject);
        }

        Vector3 fallbackHitWorldPosition = ResolveFallbackHitWorldPosition();
        CalloutSpawnSource spawnSource = ResolveJudgementCalloutSpawnPose(
            fallbackHitWorldPosition,
            out Vector3 originWorld,
            out Vector3 mainDirectionWorld);
        float halfCone = Mathf.Max(0f, coneAngle) * 0.5f;
        Vector3 directionWorld = Quaternion.AngleAxis(
            Random.Range(-halfCone, halfCone),
            Vector3.forward) * mainDirectionWorld;
        directionWorld.Normalize();

        GameObject calloutObject = new($"Judgement {judgement}");
        TextMeshPro label = calloutObject.AddComponent<TextMeshPro>();
        label.text = judgement.ToString().ToUpperInvariant();
        label.fontSize = Mathf.Max(1f, fontSize);
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        label.color = CalloutColor(judgement);
        label.sortingOrder = 100;

        // TextMeshPro can establish its required transform components when it is
        // added. Apply the final pose afterwards so no setup or parenting step can
        // reinterpret a world-space origin as local/anchored space.
        calloutObject.transform.rotation =
            Quaternion.FromToRotation(Vector3.up, directionWorld);
        calloutObject.transform.position = originWorld;

        lastRuntimeSpawnOrigin = calloutObject.transform.position;
        lastRuntimeTravelDirection = directionWorld;
        hasRuntimeSpawnPose = true;

        if (judgementCalloutDebugLogging)
        {
            Debug.Log(
                $"Judgement callout: source={spawnSource}, " +
                $"anchor={ResolveSpawnSourceName(spawnSource)}, " +
                $"originWorld={lastRuntimeSpawnOrigin:F3}, " +
                $"directionWorld={lastRuntimeTravelDirection:F3}, " +
                $"fallbackHitWorldPosition={fallbackHitWorldPosition:F3}",
                this);
        }

        activeCallouts.Add(label);
        StartCoroutine(AnimateCallout(
            label,
            lastRuntimeSpawnOrigin,
            lastRuntimeTravelDirection));
    }

    private IEnumerator AnimateCallout(TextMeshPro label, Vector3 origin, Vector3 direction)
    {
        float lifetime = Mathf.Max(0.1f, duration);
        Color startColor = label.color;
        Vector3 baseScale = label.transform.localScale;
        for (float elapsed = 0f; elapsed < lifetime && label != null; elapsed += Time.deltaTime)
        {
            float t = Mathf.Clamp01(elapsed / lifetime);
            float eased = 1f - (1f - t) * (1f - t);
            label.transform.position = origin + direction * (moveDistance * eased);
            label.transform.localScale = baseScale * Mathf.Lerp(scalePunch, 1f, eased);
            label.color = new Color(startColor.r, startColor.g, startColor.b, 1f - t);
            yield return null;
        }

        if (label != null)
        {
            activeCallouts.Remove(label);
            Destroy(label.gameObject);
        }
    }

    private CalloutSpawnSource ResolveJudgementCalloutSpawnPose(
        Vector3 fallbackHitWorldPosition,
        out Vector3 originWorld,
        out Vector3 directionWorld)
    {
        Transform reference;
        CalloutSpawnSource source;

        if (calloutAnchor != null)
        {
            reference = calloutAnchor;
            source = CalloutSpawnSource.Anchor;
        }
        else
        {
            reference = ResolveCharacterRoot();
            source = reference != null
                ? CalloutSpawnSource.CharacterRoot
                : CalloutSpawnSource.FallbackHitPoint;
        }

        if (reference != null)
        {
            originWorld = reference.TransformPoint(localOffset);
            directionWorld = reference.TransformDirection(coneDirection);
        }
        else
        {
            originWorld = fallbackHitWorldPosition;
            directionWorld = coneDirection;
        }

        directionWorld = directionWorld.sqrMagnitude < 0.0001f
            ? Vector3.up
            : directionWorld.normalized;
        return source;
    }

    private Transform ResolveCharacterRoot()
    {
        if (characterRenderer != null)
            return characterRenderer.transform.parent != null
                ? characterRenderer.transform.parent
                : characterRenderer.transform;
        return characterPresentation != null
            ? characterPresentation.transform
            : null;
    }

    private Vector3 ResolveFallbackHitWorldPosition()
    {
        return gameController != null && gameController.hitPoint != null
            ? gameController.hitPoint.position
            : transform.position;
    }

    private string ResolveSpawnSourceName(CalloutSpawnSource source)
    {
        return source switch
        {
            CalloutSpawnSource.Anchor =>
                calloutAnchor != null ? calloutAnchor.name : "<missing anchor>",
            CalloutSpawnSource.CharacterRoot =>
                ResolveCharacterRoot() != null
                    ? ResolveCharacterRoot().name
                    : "<missing character root>",
            _ => gameController != null && gameController.hitPoint != null
                ? gameController.hitPoint.name
                : name
        };
    }

    private void ClearActiveCallouts()
    {
        for (int i = activeCallouts.Count - 1; i >= 0; i--)
            if (activeCallouts[i] != null)
                Destroy(activeCallouts[i].gameObject);
        activeCallouts.Clear();
    }

    private void OnDrawGizmos()
    {
#if UNITY_EDITOR
        if (!judgementCalloutDebugGizmos)
            return;

        Vector3 fallbackHitWorldPosition = ResolveFallbackHitWorldPosition();
        ResolveJudgementCalloutSpawnPose(
            fallbackHitWorldPosition,
            out Vector3 origin,
            out Vector3 direction);
        float distance = Mathf.Max(0.1f, moveDistance);
        float halfCone = Mathf.Max(0f, coneAngle) * 0.5f;
        Vector3 leftBoundary = Quaternion.AngleAxis(-halfCone, Vector3.forward) * direction;
        Vector3 rightBoundary = Quaternion.AngleAxis(halfCone, Vector3.forward) * direction;
        Vector3 tip = origin + direction * distance;

        Gizmos.color = new Color(1f, 0.8f, 0.1f, 1f);
        Gizmos.DrawSphere(origin, 0.075f);
        Gizmos.DrawLine(origin, tip);
        DrawArrowHead(tip, direction, distance);

        Gizmos.color = new Color(0.2f, 0.85f, 1f, 0.8f);
        Gizmos.DrawLine(origin, origin + leftBoundary * distance);
        Gizmos.DrawLine(origin, origin + rightBoundary * distance);

        if (Application.isPlaying && hasRuntimeSpawnPose)
        {
            Gizmos.color = new Color(1f, 0.2f, 0.85f, 1f);
            Gizmos.DrawWireSphere(lastRuntimeSpawnOrigin, 0.1f);
            Vector3 runtimeTip =
                lastRuntimeSpawnOrigin + lastRuntimeTravelDirection * distance;
            Gizmos.DrawLine(lastRuntimeSpawnOrigin, runtimeTip);
            DrawArrowHead(
                runtimeTip,
                lastRuntimeTravelDirection,
                distance);
        }
#endif
    }

    private static void DrawArrowHead(Vector3 tip, Vector3 direction, float distance)
    {
        float headLength = Mathf.Min(0.2f, distance * 0.25f);
        Vector3 back = -direction * headLength;
        Gizmos.DrawLine(tip, tip + Quaternion.AngleAxis(28f, Vector3.forward) * back);
        Gizmos.DrawLine(tip, tip + Quaternion.AngleAxis(-28f, Vector3.forward) * back);
    }

    private static Color CalloutColor(RhythmJudgement judgement)
    {
        return judgement switch
        {
            RhythmJudgement.Perfect => new Color(1f, 0.9f, 0.2f),
            RhythmJudgement.Good => new Color(0.25f, 1f, 0.55f),
            RhythmJudgement.Bad => new Color(1f, 0.55f, 0.2f),
            _ => new Color(1f, 0.25f, 0.3f)
        };
    }
}
