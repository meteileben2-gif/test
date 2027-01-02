using UnityEngine;

// MP-FIX v3 pack ------------------------------------------------------------
// Unity 6 removed the built-in GUITexture / GUIText components. Most legacy
// scripts in this project were migrated to UnityEngine.UI.RawImage / UI.Text
// in FIXPACK v3. What remains here:
//  1) LegacyGUICompat.HitTest(this Component, Vector2) - always compiled,
//     replaces GUITexture.HitTest(screenPosition) at legacy call sites
//     (now invoked on Transform / RawImage receivers). Null-safe: a missing
//     component simply never registers a hit.
//  2) GUITexture / GUIText fallback shims - ONLY compiled on Unity 6+
//     (#if UNITY_6000_0_OR_NEWER); on Unity 2022.3 LTS the real built-in
//     types are used and this section is empty.

public static class LegacyGUICompat
{
    public static bool HitTest(this Component c, Vector2 screenPosition)
    {
        if (c == null) return false;
        Transform t = c.transform;
        float w = Mathf.Abs(t.localScale.x) * Screen.width;
        float h = Mathf.Abs(t.localScale.y) * Screen.height;
        if (w < 1f || h < 1f)
        {
            UnityEngine.UI.RawImage ri = c as UnityEngine.UI.RawImage;
            if (ri != null && ri.texture != null)
            {
                w = ri.texture.width;
                h = ri.texture.height;
            }
            else
            {
                w = 100f;
                h = 100f;
            }
        }
        float centerX = t.position.x * Screen.width;
        float centerY = Screen.height - t.position.y * Screen.height; // to GUI coords (top-left origin)
        Rect rect = new Rect(centerX - w * 0.5f, centerY - h * 0.5f, w, h);
        Vector2 guiPoint = new Vector2(screenPosition.x, Screen.height - screenPosition.y);
        return rect.Contains(guiPoint);
    }
}

#if UNITY_6000_0_OR_NEWER

public class GUITexture : MonoBehaviour
{
    public Texture texture;
    public Color color = Color.white;

    private Rect pixelInsetRect;

    public Rect pixelInset
    {
        get { return pixelInsetRect; }
        set { pixelInsetRect = value; }
    }

    public Rect GetPixelRect()
    {
        float w = Screen.width;
        float h = Screen.height;
        if (pixelInsetRect.width > 0f || pixelInsetRect.height > 0f)
        {
            // pixelInset is in screen coordinates (origin bottom-left, like
            // Input.touch positions). Convert to GUI coords (top-left).
            return new Rect(pixelInsetRect.x, h - pixelInsetRect.y - pixelInsetRect.height,
                pixelInsetRect.width, pixelInsetRect.height);
        }

        float rectW = Mathf.Abs(transform.localScale.x) * w;
        float rectH = Mathf.Abs(transform.localScale.y) * h;
        if (rectW < 1f) rectW = texture != null ? texture.width : 100f;
        if (rectH < 1f) rectH = texture != null ? texture.height : 100f;
        float centerX = transform.position.x * w;
        float centerY = transform.position.y * h; // screen coords, bottom-left origin
        return new Rect(centerX - rectW * 0.5f, h - centerY - rectH * 0.5f, rectW, rectH);
    }

    private void OnGUI()
    {
        if (!enabled || texture == null) return;
        Color prev = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(GetPixelRect(), texture, ScaleMode.StretchToFill, true);
        GUI.color = prev;
    }
}

public class GUIText : MonoBehaviour
{
    public string text = "";
    public Color color = Color.white;
    public int fontSize = 24;
    public TextAnchor alignment = TextAnchor.UpperLeft; // MP-FIX v3: GUIStyle.alignment is TextAnchor (v2 wrongly used TextAlignment, breaking this file)

    public Rect GetPixelRect()
    {
        float w = Mathf.Abs(transform.localScale.x) * Screen.width;
        float h = Mathf.Abs(transform.localScale.y) * Screen.height;
        if (w < 10f) w = 300f;
        if (h < 10f) h = 50f;
        float centerX = transform.position.x * Screen.width;
        float centerY = transform.position.y * Screen.height;
        return new Rect(centerX - w * 0.5f, Screen.height - centerY - h * 0.5f, w, h);
    }

    private void OnGUI()
    {
        if (!enabled) return;
        GUIStyle style = new GUIStyle(GUI.skin.label);
        style.fontSize = fontSize;
        style.alignment = alignment;
        style.normal.textColor = color;
        GUI.Label(GetPixelRect(), text, style);
    }
}
#endif
