using System;
using System.Collections.Generic;
using UnityEngine;

public enum RhythmCharacterPresentationContext
{
    Default,
    Gameplay,
    Result,
    Leaderboard
}

[Serializable]
public class RhythmCharacterFormPresentation
{
    public RhythmFinalForm form = RhythmFinalForm.Rabbit;
    public string displayName = "Form";
    public Sprite baseSprite;
    public RuntimeAnimatorController gameplayAnimatorController;
    public RuntimeAnimatorController resultAnimatorController;
    public RuntimeAnimatorController leaderboardAnimatorController;
}

[DisallowMultipleComponent]
public class RhythmCharacterPresentation : MonoBehaviour
{
    public const string FailTrigger = "Fail";

    [Header("Character Components")]
    [SerializeField] private SpriteRenderer characterRenderer;
    [SerializeField] private Animator characterAnimator;

    [Header("Gameplay Event Sources")]
    [SerializeField] private RhythmGameController gameController;
    [SerializeField] private RhythmScoreSystem scoreSystem;
    [SerializeField] private RhythmEvolutionSystem evolutionSystem;

    [Header("Form Presentations")]
    [SerializeField] private RhythmFinalForm defaultForm = RhythmFinalForm.Rabbit;
    [SerializeField] private List<RhythmCharacterFormPresentation> forms = new()
    {
        new RhythmCharacterFormPresentation { form = RhythmFinalForm.Worm, displayName = "Worm" },
        new RhythmCharacterFormPresentation { form = RhythmFinalForm.Frog, displayName = "Frog" },
        new RhythmCharacterFormPresentation { form = RhythmFinalForm.Rabbit, displayName = "Rabbit" },
        new RhythmCharacterFormPresentation { form = RhythmFinalForm.Queen, displayName = "Queen" }
    };

    [Header("Animator Safety")]
    [Tooltip("When enabled, a missing trigger is ignored and warned about once. Missing parameters never throw.")]
    [SerializeField] private bool warnAboutMissingTriggers = true;

    private readonly HashSet<int> availableTriggers = new();
    private readonly HashSet<string> warnedMissingTriggers = new(StringComparer.Ordinal);
    private string queuedOutcomeTrigger;
    private RhythmFinalForm displayedForm;
    private RhythmCharacterPresentationContext context = RhythmCharacterPresentationContext.Default;

    public SpriteRenderer CharacterRenderer => characterRenderer;
    public RhythmFinalForm DisplayedForm => displayedForm;
    public RhythmCharacterPresentationContext Context => context;

    private void Awake()
    {
        AutoFindReferences();
    }

    private void OnEnable()
    {
        AutoFindReferences();
        if (gameController != null)
            gameController.InputPressed += HandleInputPressed;
        if (scoreSystem != null)
            scoreSystem.OnJudgementResolved += HandleJudgement;
        if (evolutionSystem != null)
            evolutionSystem.FormChanged += HandleFormChanged;

        ShowGameplayForm(evolutionSystem != null ? evolutionSystem.CurrentForm : defaultForm);
    }

    private void OnDisable()
    {
        if (gameController != null)
            gameController.InputPressed -= HandleInputPressed;
        if (scoreSystem != null)
            scoreSystem.OnJudgementResolved -= HandleJudgement;
        if (evolutionSystem != null)
            evolutionSystem.FormChanged -= HandleFormChanged;
    }

    private void LateUpdate()
    {
        if (string.IsNullOrEmpty(queuedOutcomeTrigger))
            return;

        string trigger = queuedOutcomeTrigger;
        queuedOutcomeTrigger = null;
        TrySetTrigger(trigger);
    }

    public void ShowGameplayForm(RhythmFinalForm form)
    {
        ApplyForm(form, RhythmCharacterPresentationContext.Gameplay);
    }

    public void ShowResultForm(RhythmFinalForm form)
    {
        ApplyForm(form, RhythmCharacterPresentationContext.Result);
    }

    public void ShowLeaderboardForm(RhythmFinalForm form)
    {
        ApplyForm(form, RhythmCharacterPresentationContext.Leaderboard);
    }

    public void ResetToDefaultForm()
    {
        ApplyForm(defaultForm, RhythmCharacterPresentationContext.Default);
    }

    public void TriggerPress(string inputType)
    {
        string suffix = NormalizeInputType(inputType);
        if (!string.IsNullOrEmpty(suffix))
            TrySetTrigger("Press_" + suffix);
    }

    public void TriggerSuccess(string inputType)
    {
        string suffix = NormalizeInputType(inputType);
        if (!string.IsNullOrEmpty(suffix))
            queuedOutcomeTrigger = "Success_" + suffix;
    }

    public void TriggerFailure()
    {
        queuedOutcomeTrigger = FailTrigger;
    }

    private void HandleInputPressed(string inputType)
    {
        if (context == RhythmCharacterPresentationContext.Gameplay)
            TriggerPress(inputType);
    }

    private void HandleJudgement(RhythmJudgement judgement, string obstacleType)
    {
        if (context != RhythmCharacterPresentationContext.Gameplay)
            return;

        if (judgement is RhythmJudgement.Perfect or RhythmJudgement.Good)
            TriggerSuccess(obstacleType);
        else
            TriggerFailure();
    }

    private void HandleFormChanged(RhythmFinalForm form)
    {
        if (context == RhythmCharacterPresentationContext.Gameplay)
            ApplyForm(form, RhythmCharacterPresentationContext.Gameplay);
    }

    private void ApplyForm(RhythmFinalForm form, RhythmCharacterPresentationContext newContext)
    {
        AutoFindReferences();
        displayedForm = form;
        context = newContext;
        queuedOutcomeTrigger = null;

        RhythmCharacterFormPresentation definition = FindDefinition(form) ?? FindDefinition(defaultForm);
        RuntimeAnimatorController controller = ResolveController(definition, newContext);

        if (characterAnimator != null)
        {
            characterAnimator.enabled = controller != null;
            if (characterAnimator.runtimeAnimatorController != controller)
                characterAnimator.runtimeAnimatorController = controller;
            RebuildTriggerCache();
        }

        if (characterRenderer != null)
        {
            characterRenderer.color = Color.white;
            if (definition != null && definition.baseSprite != null)
                characterRenderer.sprite = definition.baseSprite;
        }
    }

    private RhythmCharacterFormPresentation FindDefinition(RhythmFinalForm form)
    {
        if (forms == null)
            return null;
        return forms.Find(x => x != null && x.form == form);
    }

    private static RuntimeAnimatorController ResolveController(
        RhythmCharacterFormPresentation definition,
        RhythmCharacterPresentationContext presentationContext)
    {
        if (definition == null)
            return null;

        return presentationContext switch
        {
            RhythmCharacterPresentationContext.Result =>
                definition.resultAnimatorController != null
                    ? definition.resultAnimatorController
                    : definition.gameplayAnimatorController,
            RhythmCharacterPresentationContext.Leaderboard =>
                definition.leaderboardAnimatorController != null
                    ? definition.leaderboardAnimatorController
                    : definition.resultAnimatorController != null
                        ? definition.resultAnimatorController
                        : definition.gameplayAnimatorController,
            _ => definition.gameplayAnimatorController
        };
    }

    private void TrySetTrigger(string triggerName)
    {
        if (characterAnimator == null || !characterAnimator.enabled ||
            characterAnimator.runtimeAnimatorController == null || string.IsNullOrEmpty(triggerName))
            return;

        int hash = Animator.StringToHash(triggerName);
        if (!availableTriggers.Contains(hash))
        {
            if (warnAboutMissingTriggers && warnedMissingTriggers.Add(triggerName))
                Debug.LogWarning($"Animator controller '{characterAnimator.runtimeAnimatorController.name}' has no Trigger parameter named '{triggerName}'.", this);
            return;
        }

        characterAnimator.SetTrigger(hash);
    }

    private void RebuildTriggerCache()
    {
        availableTriggers.Clear();
        if (characterAnimator == null || characterAnimator.runtimeAnimatorController == null)
            return;

        foreach (AnimatorControllerParameter parameter in characterAnimator.parameters)
            if (parameter.type == AnimatorControllerParameterType.Trigger)
                availableTriggers.Add(parameter.nameHash);
    }

    private void AutoFindReferences()
    {
        characterRenderer ??= GetComponent<SpriteRenderer>() ?? GetComponentInChildren<SpriteRenderer>();
        characterAnimator ??= GetComponent<Animator>() ?? GetComponentInChildren<Animator>();
        evolutionSystem ??= GetComponentInParent<RhythmEvolutionSystem>() ?? FindAnyObjectByType<RhythmEvolutionSystem>();
        gameController ??= FindAnyObjectByType<RhythmGameController>();
        scoreSystem ??= FindAnyObjectByType<RhythmScoreSystem>();
    }

    private static string NormalizeInputType(string inputType)
    {
        if (string.IsNullOrWhiteSpace(inputType))
            return string.Empty;

        string normalized = inputType.Trim().ToUpperInvariant().Replace('-', '_').Replace(' ', '_');
        return normalized switch
        {
            "A" or "B" or "A_B" or "UP" or "DOWN" or
            "A_UP" or "A_DOWN" or "B_UP" or "B_DOWN" => normalized,
            _ => string.Empty
        };
    }
}
