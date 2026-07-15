using UnityEngine;

[CreateAssetMenu(menuName = "Rhythm Game/Obstacle SFX Set")]
public class ObstacleSfxSet : ScriptableObject
{
    [Header("Success Hit SFX")]
    public AudioClip successA;
    public AudioClip successB;
    public AudioClip successUp;
    public AudioClip successDown;
    public AudioClip successAB;
    public AudioClip successAUp;
    public AudioClip successADown;
    public AudioClip successBUp;
    public AudioClip successBDown;

    [Header("Fail Hit SFX")]
    public AudioClip failA;
    public AudioClip failB;
    public AudioClip failUp;
    public AudioClip failDown;
    public AudioClip failAB;
    public AudioClip failAUp;
    public AudioClip failADown;
    public AudioClip failBUp;
    public AudioClip failBDown;

    public AudioClip GetSuccessClip(string type)
    {
        switch (type)
        {
            case "A": return successA;
            case "B": return successB;
            case "UP": return successUp;
            case "DOWN": return successDown;
            case "A_B": return successAB;
            case "A_UP": return successAUp;
            case "A_DOWN": return successADown;
            case "B_UP": return successBUp;
            case "B_DOWN": return successBDown;
            default: return null;
        }
    }

    public AudioClip GetFailClip(string type)
    {
        switch (type)
        {
            case "A": return failA;
            case "B": return failB;
            case "UP": return failUp;
            case "DOWN": return failDown;
            case "A_B": return failAB;
            case "A_UP": return failAUp;
            case "A_DOWN": return failADown;
            case "B_UP": return failBUp;
            case "B_DOWN": return failBDown;
            default: return null;
        }
    }
}
