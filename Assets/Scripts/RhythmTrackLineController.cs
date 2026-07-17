using System;
using System.Collections.Generic;
using UnityEngine;

public enum RhythmTrackLineState
{
    Calm,
    Vibrating,
    Excited,
    Danger
}

[Serializable]
public class RhythmTrackLineStateStyle
{
    public RhythmTrackLineState state = RhythmTrackLineState.Calm;
    public Color color = Color.white;
    [Min(0.001f)] public float width = 0.08f;
    [Min(0f)] public float vibrationIntensity;
    [Min(0.01f)] public float vibrationFrequency = 1.5f;
    [Min(0f)] public float vibrationSpeed = 8f;
}

[DisallowMultipleComponent]
public class RhythmTrackLineController : MonoBehaviour
{
    [Header("Line Shape")]
    [SerializeField, Min(2f)] private float length = 180f;
    [SerializeField, Range(8, 512)] private int pointCount = 192;
    [SerializeField] private bool useWorldSpace;
    [SerializeField] private int sortingOrder = -2;

    [Header("Dog-Centered Vibration")]
    [Tooltip("Gameplay character root. The vibration is strongest behind this transform and settles after it.")]
    [SerializeField] private Transform characterAnchor;
    [Tooltip("Used when no character anchor is assigned, in this line's local X space.")]
    [SerializeField] private float fallbackCharacterLocalX = -7f;
    [Tooltip("Distance behind the dog where the line reaches full vibration.")]
    [SerializeField, Min(0f)] private float fullVibrationBehindDistance = 0.8f;
    [Tooltip("Distance after the dog over which vibration fades to a stable line.")]
    [SerializeField, Min(0.01f)] private float settleDistanceAfterCharacter = 2.2f;
    [Tooltip("Keeps the strongest vibration visually underneath/just behind the dog.")]
    [SerializeField] private float vibrationCenterOffset = -0.2f;

    [Header("Depth Echoes")]
    [SerializeField] private Vector3 firstEchoOffset = new(0f, -0.035f, 0.22f);
    [SerializeField] private Vector3 secondEchoOffset = new(0f, -0.07f, 0.44f);
    [SerializeField, Range(0f, 1f)] private float firstEchoAlpha = 0.24f;
    [SerializeField, Range(0f, 1f)] private float secondEchoAlpha = 0.11f;
    [SerializeField, Range(0.1f, 2f)] private float echoWidthMultiplier = 0.82f;
    [SerializeField, Range(0f, 2f)] private float echoVibrationMultiplier = 0.72f;

    [Header("State Transition")]
    [SerializeField] private RhythmTrackLineState initialState = RhythmTrackLineState.Calm;
    [SerializeField, Min(0.01f)] private float defaultTransitionSeconds = 0.3f;
    [SerializeField] private List<RhythmTrackLineStateStyle> states = new()
    {
        new RhythmTrackLineStateStyle
        {
            state = RhythmTrackLineState.Calm,
            color = Color.white,
            width = 0.08f,
            vibrationIntensity = 0f,
            vibrationFrequency = 1.2f,
            vibrationSpeed = 5f
        },
        new RhythmTrackLineStateStyle
        {
            state = RhythmTrackLineState.Vibrating,
            color = new Color(0.35f, 0.95f, 1f),
            width = 0.085f,
            vibrationIntensity = 0.08f,
            vibrationFrequency = 1.8f,
            vibrationSpeed = 8f
        },
        new RhythmTrackLineStateStyle
        {
            state = RhythmTrackLineState.Excited,
            color = new Color(1f, 0.85f, 0.2f),
            width = 0.095f,
            vibrationIntensity = 0.14f,
            vibrationFrequency = 2.4f,
            vibrationSpeed = 11f
        },
        new RhythmTrackLineStateStyle
        {
            state = RhythmTrackLineState.Danger,
            color = new Color(1f, 0.16f, 0.22f),
            width = 0.11f,
            vibrationIntensity = 0.24f,
            vibrationFrequency = 3.2f,
            vibrationSpeed = 15f
        }
    };

    private readonly List<LineRenderer> renderers = new(3);
    private Vector3[] positions;
    private Material runtimeMaterial;
    private RhythmTrackLineStateStyle activeStyle;
    private RhythmTrackLineState currentState;
    private Color currentColor = Color.white;
    private Color targetColor = Color.white;
    private float currentWidth = 0.08f;
    private float targetWidth = 0.08f;
    private float currentIntensity;
    private float transitionSeconds;
    private float overrideIntensity;
    private float vibrationEndTime = float.PositiveInfinity;
    private bool vibrationOverrideActive;
    private bool stateVibrationSuppressed;
    private SpriteRenderer replacedSpriteRenderer;

    public static RhythmTrackLineController Instance { get; private set; }
    public RhythmTrackLineState CurrentState => currentState;
    public bool IsVibrating => currentIntensity > 0.001f || vibrationOverrideActive;

    private void Awake()
    {
        Instance = this;
        replacedSpriteRenderer = GetComponent<SpriteRenderer>();
        if (replacedSpriteRenderer != null)
            replacedSpriteRenderer.enabled = false;

        EnsureRenderers();
        SetState(initialState, 0f);
        RenderLine();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
        if (runtimeMaterial != null)
            Destroy(runtimeMaterial);
    }

    private void Update()
    {
        if (vibrationOverrideActive && !float.IsPositiveInfinity(vibrationEndTime) && Time.time >= vibrationEndTime)
        {
            vibrationOverrideActive = false;
            vibrationEndTime = float.PositiveInfinity;
        }

        float response = transitionSeconds <= 0f
            ? 1f
            : 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.01f, transitionSeconds));
        float baseIntensity = stateVibrationSuppressed || activeStyle == null ? 0f : activeStyle.vibrationIntensity;
        float targetIntensity = vibrationOverrideActive ? overrideIntensity : baseIntensity;

        currentIntensity = Mathf.Lerp(currentIntensity, targetIntensity, response);
        currentColor = Color.Lerp(currentColor, targetColor, response);
        currentWidth = Mathf.Lerp(currentWidth, targetWidth, response);
        RenderLine();
    }

    public void SetState(RhythmTrackLineState state, float transitionTime = -1f)
    {
        currentState = state;
        activeStyle = FindStyle(state) ?? FindStyle(RhythmTrackLineState.Calm);
        stateVibrationSuppressed = false;
        transitionSeconds = ResolveTransitionTime(transitionTime);

        if (activeStyle == null)
            return;

        targetColor = activeStyle.color;
        targetWidth = activeStyle.width;
        if (transitionSeconds <= 0f)
        {
            currentColor = targetColor;
            currentWidth = targetWidth;
            currentIntensity = activeStyle.vibrationIntensity;
        }
    }

    /// <summary>
    /// Starts a vibration. Omit duration (or pass a negative value) to keep vibrating
    /// until Calm or StopVibration is called.
    /// </summary>
    public void Vibrate(float intensity, float duration = -1f)
    {
        vibrationOverrideActive = true;
        stateVibrationSuppressed = false;
        overrideIntensity = Mathf.Max(0f, intensity);
        vibrationEndTime = duration < 0f ? float.PositiveInfinity : Time.time + duration;
    }

    /// <summary>Stops vibration while preserving the current state color and width.</summary>
    public void Calm(float transitionTime = -1f)
    {
        StopVibration(transitionTime);
    }

    public void StopVibration(float transitionTime = -1f)
    {
        vibrationOverrideActive = false;
        vibrationEndTime = float.PositiveInfinity;
        stateVibrationSuppressed = true;
        transitionSeconds = ResolveTransitionTime(transitionTime);
    }

    public void SetColor(Color color, float transitionTime = -1f)
    {
        targetColor = color;
        transitionSeconds = ResolveTransitionTime(transitionTime);
        if (transitionSeconds <= 0f)
            currentColor = targetColor;
    }

    public void ResetColor(float transitionTime = -1f)
    {
        SetColor(activeStyle != null ? activeStyle.color : Color.white, transitionTime);
    }

    public void SetWidth(float width, float transitionTime = -1f)
    {
        targetWidth = Mathf.Max(0.001f, width);
        transitionSeconds = ResolveTransitionTime(transitionTime);
        if (transitionSeconds <= 0f)
            currentWidth = targetWidth;
    }

    private void EnsureRenderers()
    {
        if (renderers.Count == 3 && renderers.TrueForAll(x => x != null))
            return;

        renderers.Clear();
        runtimeMaterial = CreateLineMaterial();
        renderers.Add(ConfigureRenderer(GetComponent<LineRenderer>() ?? gameObject.AddComponent<LineRenderer>(), "Main Line", 0));
        renderers.Add(CreateEchoRenderer("Track Echo Near", firstEchoOffset, 1));
        renderers.Add(CreateEchoRenderer("Track Echo Far", secondEchoOffset, 2));
        ResizePositionBuffer();
    }

    private LineRenderer CreateEchoRenderer(string objectName, Vector3 localOffset, int index)
    {
        GameObject echoObject = new(objectName);
        echoObject.transform.SetParent(transform, false);
        echoObject.transform.localPosition = localOffset;
        return ConfigureRenderer(echoObject.AddComponent<LineRenderer>(), objectName, index);
    }

    private LineRenderer ConfigureRenderer(LineRenderer lineRenderer, string rendererName, int index)
    {
        lineRenderer.name = rendererName;
        lineRenderer.useWorldSpace = useWorldSpace;
        lineRenderer.alignment = LineAlignment.View;
        lineRenderer.textureMode = LineTextureMode.Stretch;
        lineRenderer.numCapVertices = 3;
        lineRenderer.numCornerVertices = 2;
        lineRenderer.positionCount = Mathf.Max(8, pointCount);
        lineRenderer.sharedMaterial = runtimeMaterial;
        lineRenderer.sortingOrder = sortingOrder - index;
        lineRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lineRenderer.receiveShadows = false;
        return lineRenderer;
    }

    private void ResizePositionBuffer()
    {
        int safePointCount = Mathf.Max(8, pointCount);
        if (positions == null || positions.Length != safePointCount)
            positions = new Vector3[safePointCount];
        foreach (LineRenderer lineRenderer in renderers)
            lineRenderer.positionCount = safePointCount;
    }

    private void RenderLine()
    {
        EnsureRenderers();
        ResizePositionBuffer();
        float frequency = activeStyle != null ? activeStyle.vibrationFrequency : 1.5f;
        float speed = activeStyle != null ? activeStyle.vibrationSpeed : 8f;
        float time = Time.time * speed;
        float characterX = GetCharacterLocalX() + vibrationCenterOffset;

        for (int rendererIndex = 0; rendererIndex < renderers.Count; rendererIndex++)
        {
            LineRenderer lineRenderer = renderers[rendererIndex];
            float amplitude = currentIntensity * (rendererIndex == 0 ? 1f : echoVibrationMultiplier);
            float phaseOffset = rendererIndex * 1.37f;

            for (int i = 0; i < positions.Length; i++)
            {
                float t = positions.Length <= 1 ? 0f : i / (positions.Length - 1f);
                float x = Mathf.Lerp(-length * 0.5f, length * 0.5f, t);
                float envelope = GetVibrationEnvelope(x, characterX);
                float wave = GetJaggedNoise(x, frequency, time, rendererIndex, phaseOffset);
                positions[i] = new Vector3(x, wave * amplitude * envelope, 0f);
            }

            lineRenderer.SetPositions(positions);
            float widthMultiplier = rendererIndex == 0 ? 1f : echoWidthMultiplier;
            lineRenderer.startWidth = lineRenderer.endWidth = currentWidth * widthMultiplier;
            Color rendererColor = GetRendererColor(rendererIndex);
            lineRenderer.startColor = rendererColor;
            lineRenderer.endColor = rendererColor;
        }
    }

    private float GetCharacterLocalX()
    {
        if (characterAnchor == null)
            return fallbackCharacterLocalX;

        return transform.InverseTransformPoint(characterAnchor.position).x;
    }

    private float GetVibrationEnvelope(float x, float characterX)
    {
        float fullAt = characterX - fullVibrationBehindDistance;
        float stableAt = characterX + settleDistanceAfterCharacter;
        if (x <= fullAt)
            return 1f;

        float fade = Mathf.InverseLerp(stableAt, fullAt, x);
        return fade * fade * (3f - 2f * fade);
    }

    private static float GetJaggedNoise(float x, float frequency, float time, int rendererIndex, float phaseOffset)
    {
        // Random values are sampled on a coarse space/time grid and linearly joined.
        // This produces sharp polygonal kinks without the regular rhythm of sine waves.
        float spatialSample = x * Mathf.Max(0.05f, frequency) + phaseOffset * 3.1f;
        int left = Mathf.FloorToInt(spatialSample);
        float spatialT = spatialSample - left;
        int timeFrame = Mathf.FloorToInt(time);
        float timeT = time - timeFrame;

        float currentLeft = SignedHash(left, timeFrame, rendererIndex);
        float currentRight = SignedHash(left + 1, timeFrame, rendererIndex);
        float nextLeft = SignedHash(left, timeFrame + 1, rendererIndex);
        float nextRight = SignedHash(left + 1, timeFrame + 1, rendererIndex);

        float current = Mathf.Lerp(currentLeft, currentRight, spatialT);
        float next = Mathf.Lerp(nextLeft, nextRight, spatialT);
        return Mathf.Lerp(current, next, timeT);
    }

    private static float SignedHash(int x, int timeFrame, int layer)
    {
        unchecked
        {
            uint hash = (uint)x * 374761393u;
            hash += (uint)timeFrame * 668265263u;
            hash += (uint)layer * 2246822519u;
            hash = (hash ^ (hash >> 13)) * 1274126177u;
            hash ^= hash >> 16;
            return (hash / (float)uint.MaxValue) * 2f - 1f;
        }
    }

    private Color GetRendererColor(int rendererIndex)
    {
        float alphaMultiplier = rendererIndex switch
        {
            1 => firstEchoAlpha,
            2 => secondEchoAlpha,
            _ => 1f
        };
        return new Color(currentColor.r, currentColor.g, currentColor.b, currentColor.a * alphaMultiplier);
    }

    private RhythmTrackLineStateStyle FindStyle(RhythmTrackLineState state)
    {
        return states?.Find(x => x != null && x.state == state);
    }

    private float ResolveTransitionTime(float transitionTime)
    {
        return transitionTime < 0f ? defaultTransitionSeconds : Mathf.Max(0f, transitionTime);
    }

    private static Material CreateLineMaterial()
    {
        Shader shader = Shader.Find("Sprites/Default") ??
                        Shader.Find("Universal Render Pipeline/Unlit") ??
                        Shader.Find("Unlit/Color");
        if (shader == null)
        {
            Debug.LogError("No compatible unlit shader was found for the rhythm track line.");
            return null;
        }

        Material material = new(shader)
        {
            name = "Runtime Rhythm Track Line Material",
            hideFlags = HideFlags.DontSave
        };
        return material;
    }
}
