using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

public class RhythmTrackProgressDisplay : MonoBehaviour
{
    [SerializeField] private RhythmGameController gameController;
    [FormerlySerializedAs("progressLine")]
    [SerializeField] private Image greenLine;
    [SerializeField] private Image yellowProgressLine;
    [SerializeField] private Color remainingColor = Color.green;
    [SerializeField] private Color elapsedColor = Color.yellow;

    private void Awake()
    {
        if (greenLine == null)
            return;

        greenLine.type = Image.Type.Simple;
        greenLine.color = remainingColor;

        if (yellowProgressLine == null)
            yellowProgressLine = CreateYellowOverlay(greenLine);

        yellowProgressLine.type = Image.Type.Filled;
        yellowProgressLine.fillMethod = Image.FillMethod.Horizontal;
        yellowProgressLine.fillOrigin = (int)Image.OriginHorizontal.Right;
        yellowProgressLine.fillAmount = 0f;
        yellowProgressLine.color = elapsedColor;
    }

    private void Update()
    {
        if (gameController == null || yellowProgressLine == null)
            return;

        float duration = gameController.SongDuration;
        yellowProgressLine.fillAmount = duration > 0f
            ? Mathf.Clamp01(gameController.SongTime / duration)
            : 0f;
    }

    private static Image CreateYellowOverlay(Image source)
    {
        GameObject overlayObject = new("Yellow Progress", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        RectTransform overlayRect = overlayObject.GetComponent<RectTransform>();
        overlayRect.SetParent(source.rectTransform, false);
        overlayRect.anchorMin = Vector2.zero;
        overlayRect.anchorMax = Vector2.one;
        overlayRect.offsetMin = Vector2.zero;
        overlayRect.offsetMax = Vector2.zero;

        Image overlay = overlayObject.GetComponent<Image>();
        overlay.sprite = source.sprite;
        overlay.material = source.material;
        overlay.raycastTarget = false;
        return overlay;
    }
}
