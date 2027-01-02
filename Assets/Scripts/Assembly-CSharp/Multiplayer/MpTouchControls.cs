using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityStandardAssets.Characters.FirstPerson;
using UnityStandardAssets.CrossPlatformInput;

namespace GrannyMP
{
    /// <summary>
    /// Android (touch) controls, built entirely in code so no scene editing is
    /// required:
    ///  - Left thumbstick drives CrossPlatformInputManager axes ("Horizontal" /
    ///    "Vertical") which the original FirstPersonController_Egen already reads.
    ///  - Dragging anywhere on the right side feeds MouseLook.TouchLookDelta
    ///    (small patch in MouseLook.cs) so you can look around on touch.
    ///  - Buttons replicate the original inputs: USE = PickUp.readyPickUp ->
    ///    pickUp = true (JoystickButton0 / E), DROP = dropObject = true
    ///    (JoystickButton1 / Space), CROUCH = playerCrawl.crouching()
    ///    (JoystickButton10), CHAT opens the chat box.
    /// Also adds PC test keys: C = crouch, T = chat, F9 = show/hide touch UI.
    /// </summary>
    public class MpTouchControls : MonoBehaviour
    {
        public bool forceShowInEditor;

        private NetManager net;
        private GameObject canvasRoot;
        private RectTransform joystickBase;
        private RectTransform joystickKnob;
        private RectTransform joystickZone;
        private bool joyActive;
        private int joyPointerId = -100;
        private Vector2 joyCenter;
        private float joyRadius = 110f;

        private RectTransform lookZone;
        private bool lookActive;
        private int lookPointerId = -100;
        private Vector2 lastLookPos;

        private PickUp pickup;
        private playerCrawl crawl;
        private CanvasScaler canvasScaler;
        private bool visibleNow;
        private bool userHidden;

        public void AttachToScene(NetManager manager)
        {
            net = manager;
            pickup = FindObjectOfType<PickUp>();
            crawl = FindObjectOfType<playerCrawl>();
            EnsureCanvas();
            UpdateVisibility(true);
        }

        private bool ShouldShow()
        {
            if (userHidden) return false;
            if (forceShowInEditor && Application.isEditor) return true;
#if UNITY_ANDROID || UNITY_IOS
            return true;
#else
            return SystemInfo.deviceType == DeviceType.Handheld || Input.touchSupported;
#endif
        }

        private void UpdateVisibility(bool force)
        {
            bool show = ShouldShow() && net != null && net.IsInGameScene;
            if (canvasRoot != null && canvasRoot.activeSelf != show) canvasRoot.SetActive(show);
            visibleNow = show;
        }

        private void EnsureCanvas()
        {
            if (canvasRoot != null) return;
            MpUIUtil.EnsureEventSystem();
            canvasRoot = new GameObject("MP_TouchControls");
            Canvas canvas = canvasRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 40;
            canvasScaler = canvasRoot.AddComponent<CanvasScaler>();
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasScaler.referenceResolution = new Vector2(1280f, 720f);
            canvasScaler.matchWidthOrHeight = 0.5f;
            canvasRoot.AddComponent<GraphicRaycaster>();

            Sprite disc = MpUIUtil.MakeDiscSprite(128, 0.92f);

            // LEFT joystick: big invisible drag zone + visible base/knob.
            joystickZone = MpUIUtil.MakeRect(canvasRoot, "MoveZone", new Vector2(260f, 260f),
                new Vector2(0f, 0f), new Vector2(150f, 150f), new Color(0f, 0f, 0f, 0f));
            Image zoneImg = joystickZone.gameObject.AddComponent<Image>();
            zoneImg.color = new Color(0f, 0f, 0f, 0f);
            zoneImg.raycastTarget = true;
            // Drag handling is done by this component via handlers attached on zone:
            MoveZoneHandler handler = joystickZone.gameObject.AddComponent<MoveZoneHandler>();
            handler.Owner = this;

            joystickBase = MpUIUtil.MakeRect(canvasRoot, "JoyBase", new Vector2(220f, 220f),
                new Vector2(0f, 0f), new Vector2(150f, 150f), new Color(1f, 1f, 1f, 0.16f));
            Image baseImg = joystickBase.gameObject.AddComponent<Image>();
            baseImg.sprite = disc;
            baseImg.raycastTarget = false;

            joystickKnob = MpUIUtil.MakeRect(canvasRoot, "JoyKnob", new Vector2(96f, 96f),
                new Vector2(0f, 0f), new Vector2(150f, 150f), new Color(1f, 1f, 1f, 0.45f));
            Image knobImg = joystickKnob.gameObject.AddComponent<Image>();
            knobImg.sprite = disc;
            knobImg.raycastTarget = false;

            // RIGHT look zone (behind buttons: added earlier = lower in hierarchy).
            lookZone = MpUIUtil.MakeRect(canvasRoot, "LookZone", new Vector2(700f, 700f),
                new Vector2(1f, 0f), new Vector2(-180f, 320f), new Color(0f, 0f, 0f, 0f));
            Image lookImg = lookZone.gameObject.AddComponent<Image>();
            lookImg.color = new Color(0f, 0f, 0f, 0f);
            lookImg.raycastTarget = true;
            LookZoneHandler lookHandler = lookZone.gameObject.AddComponent<LookZoneHandler>();
            lookHandler.Owner = this;

            // Buttons (right side, thumb reachable).
            MpUIUtil.MakeButton(canvasRoot, disc, "USE", new Vector2(1f, 0f), new Vector2(-70f, 190f), new Vector2(118f, 118f), Color.white,
                delegate { PressUse(); });
            MpUIUtil.MakeButton(canvasRoot, disc, "DROP", new Vector2(1f, 0f), new Vector2(-190f, 110f), new Vector2(100f, 100f), Color.white,
                delegate { PressDrop(); });
            MpUIUtil.MakeButton(canvasRoot, disc, "CROUCH", new Vector2(1f, 0f), new Vector2(-70f, 330f), new Vector2(100f, 100f), Color.white,
                delegate { PressCrouch(); });
        }

        // ---------------------------------------------------------------- joystick events (called by zone handlers)

        public void OnMovePointerDown(Vector2 screenPos)
        {
            if (!visibleNow) return;
            joyActive = true;
            joyCenter = screenPos;
            PositionJoystick(screenPos, Vector2.zero);
            // Move the visible base to the touch point (floating joystick).
            Vector2 anchored;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRoot.GetComponent<RectTransform>(), screenPos, null, out anchored);
            joystickBase.anchoredPosition = anchored;
            joystickKnob.anchoredPosition = anchored;
        }

        public void OnMovePointerDrag(Vector2 screenPos)
        {
            if (!joyActive) return;
            Vector2 delta = screenPos - joyCenter;
            float len = delta.magnitude;
            if (len > joyRadius) delta = delta.normalized * joyRadius;
            PositionJoystick(joyCenter, delta);

            Vector2 n = joyRadius > 0f ? delta / joyRadius : Vector2.zero;
            CrossPlatformInputManager.SetAxis("Horizontal", Mathf.Clamp(n.x, -1f, 1f));
            CrossPlatformInputManager.SetAxis("Vertical", Mathf.Clamp(n.y, -1f, 1f));
        }

        public void OnMovePointerUp()
        {
            joyActive = false;
            CrossPlatformInputManager.SetAxis("Horizontal", 0f);
            CrossPlatformInputManager.SetAxis("Vertical", 0f);
            if (joystickBase != null)
            {
                joystickBase.anchoredPosition = new Vector2(150f, 150f);
                joystickKnob.anchoredPosition = new Vector2(150f, 150f);
            }
        }

        private void PositionJoystick(Vector2 centerScreen, Vector2 deltaScreen)
        {
            if (joystickKnob == null) return;
            Vector2 anchored;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRoot.GetComponent<RectTransform>(), centerScreen + deltaScreen, null, out anchored))
                joystickKnob.anchoredPosition = anchored;
        }

        public void OnLookPointerDown(Vector2 screenPos)
        {
            lookActive = true;
            lastLookPos = screenPos;
        }

        public void OnLookPointerDrag(Vector2 screenPos)
        {
            if (!lookActive) return;
            Vector2 delta = screenPos - lastLookPos;
            lastLookPos = screenPos;
            // MouseLook multiplies by sensitivity (~2); pixels -> axis units.
            MouseLook.TouchLookDelta += new Vector2(delta.x * 0.055f, delta.y * 0.055f);
        }

        public void OnLookPointerUp()
        {
            lookActive = false;
        }

        // ---------------------------------------------------------------- actions

        private void RefreshRefs()
        {
            if (pickup == null) pickup = FindObjectOfType<PickUp>();
            if (crawl == null) crawl = FindObjectOfType<playerCrawl>();
        }

        public void PressUse()
        {
            RefreshRefs();
            if (pickup == null) return;
            if (!pickup.playerTaken && pickup.readyPickUp) pickup.pickUp = true;
            VibrateShort();
        }

        public void PressDrop()
        {
            RefreshRefs();
            if (pickup == null) return;
            if (pickup.dropObjectButton != null && pickup.dropObjectButton.activeSelf) pickup.dropObject = true;
            else pickup.dropObject = true;
            VibrateShort();
        }

        public void PressCrouch()
        {
            RefreshRefs();
            if (crawl == null) return;
            crawl.crouching();
            VibrateShort();
        }

        private void VibrateShort()
        {
            try { Handheld.Vibrate(); } catch (System.Exception) { }
        }

        private void Update()
        {
            // PC test keys (harmless on devices without keyboard).
            if (Input.GetKeyDown(KeyCode.F9)) userHidden = !userHidden;
            if (Input.GetKeyDown(KeyCode.T) && net != null && net.ChatUI != null) net.ChatUI.ToggleChatInput();
            if (Input.GetKeyDown(KeyCode.C) || Input.GetKeyDown(KeyCode.LeftControl)) PressCrouch();

            if (net != null && net.IsInGameScene != visibleNow) UpdateVisibility(false);
            if (visibleNow && !joyActive && net != null && net.IsInGameScene)
            {
                // Keep axes at zero when the stick is released (desktop keyboard
                // still works: GetAxis falls back to Input axes when no virtual
                // axis is registered... SetAxis creates one, so only zero it
                // right after release, which OnMovePointerUp already does.)
            }
        }

        // ---------------------------------------------------------------- zone handlers

        private class MoveZoneHandler : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler
        {
            public MpTouchControls Owner;
            public void OnPointerDown(PointerEventData e) { if (Owner != null) Owner.OnMovePointerDown(e.position); }
            public void OnDrag(PointerEventData e) { if (Owner != null) Owner.OnMovePointerDrag(e.position); }
            public void OnPointerUp(PointerEventData e) { if (Owner != null) Owner.OnMovePointerUp(); }
        }

        private class LookZoneHandler : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler
        {
            public MpTouchControls Owner;
            public void OnPointerDown(PointerEventData e) { if (Owner != null) Owner.OnLookPointerDown(e.position); }
            public void OnDrag(PointerEventData e) { if (Owner != null) Owner.OnLookPointerDrag(e.position); }
            public void OnPointerUp(PointerEventData e) { if (Owner != null) Owner.OnLookPointerUp(); }
        }
    }
}
