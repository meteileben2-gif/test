using UnityEngine;
using UnityEngine.UI;

namespace GrannyMP
{
    /// <summary>
    /// Floating player nameplate above a remote player model. Built in code
    /// (WorldSpace canvas), billboarded toward the local camera every frame,
    /// distance-scaled and hidden when you are standing inside the model.
    /// </summary>
    public class MpNameplate : MonoBehaviour
    {
        private Text label;
        private Canvas canvas;
        private string baseName = "Player";
        private MpPlayerInfo infoRef;

        public void Build(string playerName, Color tint)
        {
            baseName = playerName;
            canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.pixelPerfect = false;

            CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            scaler.scaleFactor = 1f;

            GraphicRaycaster raycaster = gameObject.AddComponent<GraphicRaycaster>();
            raycaster.enabled = false;
            if (canvas.GetComponent<GraphicRaycaster>() != null) canvas.GetComponent<GraphicRaycaster>().enabled = true;

            GameObject bg = new GameObject("Bg");
            bg.transform.SetParent(transform);
            Image bgImg = bg.AddComponent<Image>();
            bgImg.color = new Color(0f, 0f, 0f, 0.35f);
            RectTransform bgRt = bgImg.rectTransform;
            bgRt.sizeDelta = new Vector2(220f, 44f);
            bgRt.anchoredPosition = Vector2.zero;
            bgImg.raycastTarget = false;

            GameObject tx = new GameObject("Text");
            tx.transform.SetParent(transform);
            label = tx.AddComponent<Text>();
            label.font = MpUIUtil.GetFont();
            label.fontSize = 30;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = Color.Lerp(tint, Color.white, 0.45f);
            label.text = playerName;
            label.raycastTarget = false;
            RectTransform rt = label.rectTransform;
            rt.sizeDelta = new Vector2(220f, 44f);
            rt.anchoredPosition = Vector2.zero;

            transform.localScale = new Vector3(0.004f, 0.004f, 0.004f);
        }

        public void SetInfo(MpPlayerInfo info)
        {
            infoRef = info;
            RefreshText(info);
        }

        public void RefreshText(MpPlayerInfo info)
        {
            infoRef = info;
            if (label == null || info == null) return;
            string text = info.Name;
            if (info.Spectator) text += " [SPEC]";
            else if (info.CaughtToday) text += " [DOWN]";
            label.text = text;
        }

        private void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null) return;

            // Billboard to the camera.
            transform.rotation = cam.transform.rotation;

            Vector3 toCam = cam.transform.position - transform.position;
            float dist = toCam.magnitude;

            // Hide when basically inside the other player.
            bool show = dist > 1.3f;
            if (label != null && label.enabled != show) label.enabled = show;
            if (canvas != null && canvas.enabled != show) canvas.enabled = show;
            if (!show) return;

            // Distance scale so text stays readable but shrinks with distance.
            float s = Mathf.Clamp(dist * 0.0022f, 0.0016f, 0.0075f);
            transform.localScale = new Vector3(s, s, s);
        }
    }
}
