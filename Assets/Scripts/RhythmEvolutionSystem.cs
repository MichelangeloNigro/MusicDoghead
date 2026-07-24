using System;
using UnityEngine;

public enum LifeChargeBillboardMode
{
    Full,
    YAxisOnly
}

public class RhythmEvolutionSystem : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private RhythmScoreSystem scoreSystem;
    [SerializeField] private RhythmGameController gameController;
    [SerializeField] private SpriteRenderer characterRenderer;
    [SerializeField] private RhythmCharacterPresentation characterPresentation;

    [Header("Life Ring")]
    [SerializeField] private Sprite lifeDotSprite;
    [SerializeField] private Transform lifeRingParent;
    [SerializeField] private Vector2 lifeRingRadius = new(1.25f, 1.25f);
    [SerializeField, Min(0.01f)] private float lifeDotScale = 0.12f;
    [SerializeField] private int lifeDotSortingOrder = 32760;

    [Header("Life Charge Visuals")]
    [SerializeField] private bool faceCamera = true;
    [Tooltip("Rotate the shared life-charge plane toward the camera so dot spacing stays coherent.")]
    [SerializeField] private bool faceCameraAsGroup = true;
    [Tooltip("Optional transform that owns the generated life dots. A Life Ring group is created when empty.")]
    [SerializeField] private Transform lifeChargeGroupRoot;
    [SerializeField] private LifeChargeBillboardMode billboardMode = LifeChargeBillboardMode.Full;
    [SerializeField] private bool enableIdleMotion = true;
    [SerializeField, Min(0f)] private float bobAmplitude = 0.035f;
    [SerializeField, Min(0f)] private float bobSpeed = 1.2f;
    [SerializeField, Min(0f)] private float swayAmplitude = 0.02f;
    [SerializeField, Min(0f)] private float swaySpeed = 0.85f;
    [SerializeField, Min(0f)] private float rotationAmplitude = 2f;
    [SerializeField, Min(0f)] private float rotationSpeed = 0.7f;

    [Header("Evolution Rules")]
    [SerializeField, Min(1)] private int clearsToEvolve = 20;
    [SerializeField, Min(1)] private int queenMistakesToDevolve = 1;
    [SerializeField, Min(1)] private int mistakesToDevolve = 9;
    
    [Header("Queen Life Score Multiplier")]
    [SerializeField, Min(1)] private int queenLifeMultiplierChargesPerFullRing = 1;
    [SerializeField] private bool resetQueenLifeMultiplierWhenLeavingQueen = true;

    [Header("Life Ring Colors")]
    [SerializeField] private Color filledDotColor = Color.white;
    [SerializeField] private Color emptyDotColor = new(1f, 1f, 1f, 0.2f);

    public RhythmFinalForm CurrentForm { get; private set; } = RhythmFinalForm.Rabbit;
    public int ConsecutiveClears { get; private set; }
    public int MistakesInCurrentForm { get; private set; }

    public event Action<RhythmFinalForm> FormChanged;
    public event Action GameOver;
    public event Action<int> EndBonusApplied;
    public bool PlaylistSessionActive { get; set; }

    private SpriteRenderer[] progressDots;
    private Vector3[] lifeDotBasePositions;
    private Quaternion[] lifeDotBaseRotations;
    private float[] lifeDotPhases;
    private Camera gameplayCamera;
    private Transform resolvedLifeChargeGroupRoot;
    private Vector3 lifeChargeGroupBaseLocalPosition;
    private Quaternion lifeChargeGroupBaseLocalRotation = Quaternion.identity;

    private void OnEnable()
    {
        if (characterPresentation == null && characterRenderer != null)
            characterPresentation = characterRenderer.GetComponent<RhythmCharacterPresentation>();

        EnsureLifeRing();

        if (scoreSystem != null)
            scoreSystem.OnJudgementResolved += HandleJudgement;
        if (gameController != null)
            gameController.SongEnded += HandleSongEnded;

        ApplyFormPresentation();
        UpdateProgressDots();
    }

    private void OnDisable()
    {
        if (scoreSystem != null)
            scoreSystem.OnJudgementResolved -= HandleJudgement;
        if (gameController != null)
            gameController.SongEnded -= HandleSongEnded;
    }

    private void LateUpdate()
    {
        UpdateLifeChargeVisuals();
    }

    private void HandleJudgement(RhythmJudgement judgement, string obstacleType)
    {
        if (judgement is RhythmJudgement.Perfect or RhythmJudgement.Good)
            RegisterClear();
        else
            RegisterMistake();
    }

    private void RegisterClear()
    {
        ConsecutiveClears++;
        if (ConsecutiveClears >= clearsToEvolve)
        {
            ConsecutiveClears = 0;

            if (CurrentForm == RhythmFinalForm.Queen)
                AddQueenLifeMultiplierCharge();
            else
                Evolve();
        }
        UpdateProgressDots();
    }

    private void RegisterMistake()
    {
        ConsecutiveClears = 0;
        MistakesInCurrentForm++;
        UpdateProgressDots();

        int requiredMistakes = CurrentForm == RhythmFinalForm.Queen
            ? queenMistakesToDevolve
            : mistakesToDevolve;

        if (MistakesInCurrentForm < requiredMistakes)
            return;

        MistakesInCurrentForm = 0;
        if (CurrentForm == RhythmFinalForm.Worm)
        {
            GameOver?.Invoke();
            return;
        }

        RhythmFinalForm previousForm = CurrentForm;
        CurrentForm--;

        if (previousForm == RhythmFinalForm.Queen && resetQueenLifeMultiplierWhenLeavingQueen && scoreSystem != null)
            scoreSystem.ResetQueenLifeMultiplier();

        ApplyFormPresentation();
    }

    public void ResetEvolution()
    {
        CurrentForm = RhythmFinalForm.Rabbit;
        ConsecutiveClears = 0;
        MistakesInCurrentForm = 0;
        if (scoreSystem != null)
            scoreSystem.ResetQueenLifeMultiplier();
        ApplyFormPresentation();
        UpdateProgressDots();
    }

    public void DebugCycleForm()
    {
        CurrentForm = CurrentForm == RhythmFinalForm.Queen
            ? RhythmFinalForm.Worm
            : CurrentForm + 1;
        ConsecutiveClears = 0;
        MistakesInCurrentForm = 0;
        ApplyFormPresentation();
        UpdateProgressDots();
    }

    public void DebugTriggerGameOver()
    {
        CurrentForm = RhythmFinalForm.Worm;
        ConsecutiveClears = 0;
        MistakesInCurrentForm = mistakesToDevolve;
        ApplyFormPresentation();
        UpdateProgressDots();
        GameOver?.Invoke();
    }

    private void AddQueenLifeMultiplierCharge()
    {
        if (scoreSystem != null)
            scoreSystem.AddQueenLifeMultiplierCharge(queenLifeMultiplierChargesPerFullRing);
    }

    private void Evolve()
    {
        if (CurrentForm >= RhythmFinalForm.Queen)
            return;

        CurrentForm++;
        MistakesInCurrentForm = 0;
        ApplyFormPresentation();
    }

    private void ApplyFormPresentation()
    {
        if (characterPresentation != null)
            characterPresentation.ShowGameplayForm(CurrentForm);
        else if (characterRenderer != null)
            characterRenderer.color = Color.white;

        FormChanged?.Invoke(CurrentForm);
    }

    private void UpdateProgressDots()
    {
        if (progressDots == null)
            return;

        for (int i = 0; i < progressDots.Length; i++)
        {
            if (progressDots[i] != null)
                progressDots[i].color = i < ConsecutiveClears ? filledDotColor : emptyDotColor;
        }
    }

    private void EnsureLifeRing()
    {
        if (progressDots != null && progressDots.Length == clearsToEvolve)
            return;

        if (characterRenderer == null || lifeDotSprite == null)
            return;

        Transform parent = lifeRingParent != null
            ? lifeRingParent
            : characterRenderer.transform;

        if (lifeChargeGroupRoot != null)
        {
            resolvedLifeChargeGroupRoot = lifeChargeGroupRoot;
        }
        else
        {
            GameObject ringObject = new("Life Ring");
            ringObject.transform.SetParent(parent, false);
            resolvedLifeChargeGroupRoot = ringObject.transform;
        }
        lifeChargeGroupBaseLocalPosition = resolvedLifeChargeGroupRoot.localPosition;
        lifeChargeGroupBaseLocalRotation = resolvedLifeChargeGroupRoot.localRotation;
        progressDots = new SpriteRenderer[clearsToEvolve];
        lifeDotBasePositions = new Vector3[clearsToEvolve];
        lifeDotBaseRotations = new Quaternion[clearsToEvolve];
        lifeDotPhases = new float[clearsToEvolve];

        for (int i = 0; i < progressDots.Length; i++)
        {
            float angle = Mathf.PI * 2f * i / progressDots.Length + Mathf.PI * 0.5f;
            GameObject dotObject = new($"Life Dot {i + 1:00}");
            dotObject.transform.SetParent(resolvedLifeChargeGroupRoot, false);
            dotObject.transform.localPosition = new Vector3(
                Mathf.Cos(angle) * lifeRingRadius.x,
                Mathf.Sin(angle) * lifeRingRadius.y,
                0f
            );
            dotObject.transform.localScale = Vector3.one * lifeDotScale;

            SpriteRenderer dot = dotObject.AddComponent<SpriteRenderer>();
            dot.sprite = lifeDotSprite;
            dot.sortingLayerID = characterRenderer.sortingLayerID;
            dot.sortingOrder = lifeDotSortingOrder;
            progressDots[i] = dot;
            lifeDotBasePositions[i] = dotObject.transform.localPosition;
            lifeDotBaseRotations[i] = dotObject.transform.localRotation;
            lifeDotPhases[i] = Mathf.Repeat(i * 2.39996323f, Mathf.PI * 2f);
        }
    }

    private void UpdateLifeChargeVisuals()
    {
        if (progressDots == null || lifeDotBasePositions == null ||
            lifeDotBaseRotations == null || lifeDotPhases == null)
            return;

        if (faceCamera)
        {
            Camera activeCamera = Camera.main;
            if (activeCamera != null)
                gameplayCamera = activeCamera;
            else if (gameplayCamera != null && !gameplayCamera.isActiveAndEnabled)
                gameplayCamera = null;
        }

        float time = Time.time;
        bool animateAsGroup = faceCameraAsGroup && resolvedLifeChargeGroupRoot != null;
        if (resolvedLifeChargeGroupRoot != null)
        {
            float groupBob = enableIdleMotion
                ? Mathf.Sin(time * bobSpeed) * bobAmplitude
                : 0f;
            float groupSway = enableIdleMotion
                ? Mathf.Sin(time * swaySpeed + 1.37f) * swayAmplitude
                : 0f;
            float groupWiggle = enableIdleMotion
                ? Mathf.Sin(time * rotationSpeed + 0.73f) * rotationAmplitude
                : 0f;

            resolvedLifeChargeGroupRoot.localPosition = animateAsGroup
                ? lifeChargeGroupBaseLocalPosition + new Vector3(groupSway, groupBob, 0f)
                : lifeChargeGroupBaseLocalPosition;

            if (faceCamera && faceCameraAsGroup && gameplayCamera != null)
                resolvedLifeChargeGroupRoot.rotation =
                    GetBillboardRotation(gameplayCamera.transform) *
                    Quaternion.Euler(0f, 0f, groupWiggle);
            else
                resolvedLifeChargeGroupRoot.localRotation =
                    lifeChargeGroupBaseLocalRotation *
                    Quaternion.Euler(0f, 0f, animateAsGroup ? groupWiggle : 0f);
        }

        int count = Mathf.Min(progressDots.Length, lifeDotBasePositions.Length);
        for (int i = 0; i < count; i++)
        {
            SpriteRenderer dot = progressDots[i];
            if (dot == null)
                continue;

            Transform visual = dot.transform;
            float phase = lifeDotPhases[i];
            float bob = enableIdleMotion && !animateAsGroup
                ? Mathf.Sin(time * bobSpeed + phase) * bobAmplitude
                : 0f;
            float sway = enableIdleMotion && !animateAsGroup
                ? Mathf.Sin(time * swaySpeed + phase * 1.37f) * swayAmplitude
                : 0f;
            float wiggle = enableIdleMotion && !animateAsGroup
                ? Mathf.Sin(time * rotationSpeed + phase * 0.73f) * rotationAmplitude
                : 0f;

            visual.localPosition = lifeDotBasePositions[i] + new Vector3(sway, bob, 0f);

            if (faceCamera && !faceCameraAsGroup && gameplayCamera != null)
                visual.rotation = GetBillboardRotation(gameplayCamera.transform) * Quaternion.Euler(0f, 0f, wiggle);
            else
                visual.localRotation = lifeDotBaseRotations[i] * Quaternion.Euler(0f, 0f, wiggle);
        }
    }

    private Quaternion GetBillboardRotation(Transform cameraTransform)
    {
        if (billboardMode == LifeChargeBillboardMode.Full)
            return cameraTransform.rotation;

        return Quaternion.Euler(0f, cameraTransform.eulerAngles.y, 0f);
    }

    private void HandleSongEnded()
    {
        if (!PlaylistSessionActive)
            ApplyEndBonus();
    }

    public void CompletePlaylistSession()
    {
        PlaylistSessionActive = false;
        ApplyEndBonus();
    }

    private void ApplyEndBonus()
    {
        if (scoreSystem != null)
            EndBonusApplied?.Invoke(scoreSystem.ApplyEndBonus(CurrentForm));
    }

}
