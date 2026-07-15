using System;
using UnityEngine;

public class RhythmEvolutionSystem : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private RhythmScoreSystem scoreSystem;
    [SerializeField] private RhythmGameController gameController;
    [SerializeField] private SpriteRenderer characterRenderer;

    [Header("Life Ring")]
    [SerializeField] private Sprite lifeDotSprite;
    [SerializeField] private Transform lifeRingParent;
    [SerializeField] private Vector2 lifeRingRadius = new(1.25f, 1.25f);
    [SerializeField, Min(0.01f)] private float lifeDotScale = 0.12f;
    [SerializeField] private int lifeDotSortingOrder = 32760;

    [Header("Evolution Rules")]
    [SerializeField, Min(1)] private int clearsToEvolve = 20;
    [SerializeField, Min(1)] private int queenMistakesToDevolve = 1;
    [SerializeField, Min(1)] private int mistakesToDevolve = 9;
    [Header("Queen Life Score Multiplier")]
    [SerializeField, Min(1)] private int queenLifeMultiplierChargesPerFullRing = 1;
    [SerializeField] private bool resetQueenLifeMultiplierWhenLeavingQueen = true;

    [Header("Form Colors")]
    [SerializeField] private Color queenColor = new(1f, 0.85f, 0.25f);
    [SerializeField] private Color rabbitColor = Color.white;
    [SerializeField] private Color frogColor = new(0.25f, 1f, 0.35f);
    [SerializeField] private Color wormColor = new(0.65f, 0.35f, 0.2f);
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

    private void OnEnable()
    {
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
        if (characterRenderer != null)
            characterRenderer.color = GetFormColor(CurrentForm);

        if (scoreSystem != null)
        {
            // Queen no longer changes coupon growth. Extra Queen rings now feed
            // a separate score-only multiplier inside RhythmScoreSystem.
            scoreSystem.SetFormCouponGrowthMultiplier(1f);
        }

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

        GameObject ringObject = new("Life Ring");
        ringObject.transform.SetParent(parent, false);
        progressDots = new SpriteRenderer[clearsToEvolve];

        for (int i = 0; i < progressDots.Length; i++)
        {
            float angle = Mathf.PI * 2f * i / progressDots.Length + Mathf.PI * 0.5f;
            GameObject dotObject = new($"Life Dot {i + 1:00}");
            dotObject.transform.SetParent(ringObject.transform, false);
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
        }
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

    private Color GetFormColor(RhythmFinalForm form)
    {
        return form switch
        {
            RhythmFinalForm.Queen => queenColor,
            RhythmFinalForm.Rabbit => rabbitColor,
            RhythmFinalForm.Frog => frogColor,
            _ => wormColor
        };
    }
}
