using UnityEngine;

namespace GrannyMP
{
    /// <summary>
    /// A remote co-op player: a simple articulated figure built entirely from
    /// engine primitives (no prefabs/assets needed, so it works in every scene).
    /// It is driven by network STATE packets: position/yaw are smoothed, arms
    /// and legs swing with speed, the body crouches, and a nameplate floats
    /// overhead. The root carries a capsule collider on layer 8 (the "Player"
    /// layer) so the host's Granny eye can line-of-sight it like a real player.
    /// </summary>
    public class MpPlayerModel : MonoBehaviour
    {
        public const int PaletteSize = 8;

        private static readonly Color[] Palette = new Color[]
        {
            new Color(0.85f, 0.25f, 0.20f), // red
            new Color(0.20f, 0.45f, 0.95f), // blue
            new Color(0.25f, 0.80f, 0.35f), // green
            new Color(0.95f, 0.80f, 0.15f), // yellow
            new Color(0.65f, 0.30f, 0.90f), // purple
            new Color(0.95f, 0.55f, 0.15f), // orange
            new Color(0.95f, 0.45f, 0.75f), // pink
            new Color(0.20f, 0.85f, 0.85f), // cyan
        };

        public static Color GetColor(int index)
        {
            int i = ((index % PaletteSize) + PaletteSize) % PaletteSize;
            return Palette[i];
        }

        public int PlayerId;
        public string PlayerName = "Player";
        public int ColorIndex;
        public Transform EyeProxy;

        // Latest desired network state.
        private Vector3 targetPos;
        private float targetYaw;
        private float targetPitch;
        private bool targetCrouch;
        private float targetSpeed;
        private int targetHideMode;
        private bool hasState;

        // Visual parts.
        private Transform bodyPart;
        private Transform headPart;
        private Transform armL;
        private Transform armR;
        private Transform legL;
        private Transform legR;
        private Renderer[] tintedRenderers;
        private float walkCycle;
        private float currentCrouchBlend;
        private bool down;
        private bool downInstant;
        private MpNameplate nameplate;
        private MpPlayerInfo infoRef;

        public static MpPlayerModel Build(MpPlayerInfo info, GameObject parent)
        {
            GameObject root = new GameObject("MPPlayer_" + info.Id);
            root.transform.SetParent(parent);
            root.tag = "Player";
            root.layer = 8; // same layer as the real Player in Scene.unity
            if (info.LastStateAt > 0f) root.transform.position = info.Pos;

            // Capsule so Granny's eye linecasts can hit this player.
            CapsuleCollider col = root.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 0.9f, 0f);
            col.radius = 0.34f;
            col.height = 1.8f;

            MpPlayerModel model = root.AddComponent<MpPlayerModel>();
            model.PlayerId = info.Id;
            model.PlayerName = info.Name;
            model.ColorIndex = info.ColorIndex;
            model.infoRef = info;

            GameObject eye = new GameObject("EyeProxy");
            eye.transform.SetParent(root.transform);
            eye.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            model.EyeProxy = eye.transform;

            Color main = GetColor(info.ColorIndex);
            Color dark = Color.Lerp(main, Color.black, 0.45f);
            Color skin = new Color(0.92f, 0.72f, 0.55f);

            // Torso.
            model.bodyPart = CreatePart(root, "Torso", PrimitiveType.Cylinder,
                new Vector3(0f, 1.08f, 0f), new Vector3(0.42f, 0.52f, 0.26f), main);
            // Pelvis / shorts.
            CreatePart(root, "Pelvis", PrimitiveType.Cylinder,
                new Vector3(0f, 0.72f, 0f), new Vector3(0.38f, 0.22f, 0.24f), dark);
            // Backpack (behind, -Z local; model faces +Z).
            CreatePart(root, "Backpack", PrimitiveType.Cube,
                new Vector3(0f, 1.12f, -0.20f), new Vector3(0.34f, 0.44f, 0.16f), dark);

            // Head with hair + eyes so facing direction is readable.
            GameObject head = new GameObject("Head");
            head.transform.SetParent(root.transform);
            head.transform.localPosition = new Vector3(0f, 1.52f, 0f);
            model.headPart = head.transform;
            CreatePart(head, "Skull", PrimitiveType.Sphere,
                Vector3.zero, new Vector3(0.34f, 0.38f, 0.34f), skin);
            CreatePart(head, "Hair", PrimitiveType.Sphere,
                new Vector3(0f, 0.07f, -0.03f), new Vector3(0.36f, 0.30f, 0.36f), new Color(0.18f, 0.12f, 0.08f));
            CreatePart(head, "EyeL", PrimitiveType.Sphere,
                new Vector3(-0.06f, 0.01f, 0.15f), new Vector3(0.05f, 0.05f, 0.05f), Color.black);
            CreatePart(head, "EyeR", PrimitiveType.Sphere,
                new Vector3(0.06f, 0.01f, 0.15f), new Vector3(0.05f, 0.05f, 0.05f), Color.black);

            // Arms (pivot at shoulder so they can swing).
            model.armL = CreateLimb(root, "ArmL", new Vector3(-0.30f, 1.32f, 0f), main, skin);
            model.armR = CreateLimb(root, "ArmR", new Vector3(0.30f, 1.32f, 0f), main, skin);
            // Legs (pivot at hip).
            model.legL = CreateLimb(root, "LegL", new Vector3(-0.12f, 0.78f, 0f), dark, dark, true);
            model.legR = CreateLimb(root, "LegR", new Vector3(0.12f, 0.78f, 0f), dark, dark, true);

            // Nameplate overhead.
            GameObject plateRoot = new GameObject("Nameplate");
            plateRoot.transform.SetParent(root.transform);
            plateRoot.transform.localPosition = new Vector3(0f, 2.05f, 0f);
            model.nameplate = plateRoot.AddComponent<MpNameplate>();
            model.nameplate.Build(info.Name, main);

            model.tintedRenderers = root.GetComponentsInChildren<Renderer>();

            if (info.LastStateAt > 0f)
            {
                model.SetState(info.Pos, info.Yaw, info.Pitch, info.Crouch, info.Speed, info.Running, info.HideMode);
                model.SnapToTarget();
            }
            model.ApplyInfoVisuals();
            return model;
        }

        private static Transform CreatePart(GameObject parent, string name, PrimitiveType type, Vector3 localPos, Vector3 localScale, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent.transform);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            SetMaterialColor(go, color);
            // Primitives' own colliders would block Granny's linecasts with child
            // names; the root capsule is the one canonical hitbox. Remove theirs.
            Collider c = go.GetComponent<Collider>();
            if (c != null) Destroy(c);
            return go.transform;
        }

        private static Transform CreateLimb(GameObject root, string name, Vector3 pivotPos, Color sleeveColor, Color endColor, bool isLeg)
        {
            GameObject pivot = new GameObject(name);
            pivot.transform.SetParent(root.transform);
            pivot.transform.localPosition = pivotPos;

            float len = isLeg ? 0.72f : 0.58f;
            Color c1 = sleeveColor;
            CreatePart(pivot, name + "Upper", PrimitiveType.Cylinder,
                new Vector3(0f, -len * 0.32f, 0f), new Vector3(isLeg ? 0.15f : 0.13f, len * 0.42f, isLeg ? 0.15f : 0.13f), c1);
            CreatePart(pivot, name + "Hand", PrimitiveType.Sphere,
                new Vector3(0f, -len * 0.68f, 0f), new Vector3(0.11f, 0.11f, 0.11f), endColor);
            return pivot.transform;
        }

        private static void SetMaterialColor(GameObject go, Color color)
        {
            Renderer r = go.GetComponent<Renderer>();
            if (r == null) return;
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Mobile/Diffuse");
            if (shader == null) shader = Shader.Find("Diffuse");
            Material mat = shader != null ? new Material(shader) : new Material(Shader.Find("Standard"));
            mat.color = color;
            r.material = mat;
        }

        public void ApplyInfoVisuals()
        {
            if (nameplate != null && infoRef != null) nameplate.RefreshText(infoRef);
            if (infoRef != null && infoRef.Spectator)
            {
                foreach (Renderer r in tintedRenderers)
                {
                    if (r != null && r.material != null) r.material.color = Color.Lerp(r.material.color, Color.grey, 0.7f);
                }
            }
        }

        public void SetState(Vector3 pos, float yaw, float pitch, bool crouch, float speed, bool running, int hideMode)
        {
            targetPos = pos;
            targetYaw = yaw;
            targetPitch = pitch;
            targetCrouch = crouch;
            targetSpeed = speed;
            targetHideMode = hideMode;
            hasState = true;
        }

        public void SnapToTarget()
        {
            if (!hasState) return;
            transform.position = targetPos;
            transform.rotation = Quaternion.Euler(0f, targetYaw, 0f);
        }

        public void SetDown(bool isDown, bool instant)
        {
            down = isDown;
            downInstant = instant;
            if (nameplate != null && infoRef != null) nameplate.RefreshText(infoRef);
            UpdateVisibility();
        }

        private void UpdateVisibility()
        {
            bool visible = true;
            if (infoRef != null && infoRef.Spectator) visible = true; // still visible, greyed
            if (targetHideMode == 4 || targetHideMode == 5 || targetHideMode == 6) visible = false; // inside coffin/car
            if (down && downInstant) visible = false;
            if (nameplate != null) nameplate.gameObject.SetActive(visible);
            foreach (Renderer r in tintedRenderers)
            {
                if (r != null) r.enabled = visible;
            }
            CapsuleCollider col = GetComponent<CapsuleCollider>();
            if (col != null) col.enabled = visible && !down;
        }

        private void Update()
        {
            if (!hasState) return;

            float dt = Time.deltaTime;
            float posLerp = 1f - Mathf.Exp(-12f * dt);
            transform.position = Vector3.Lerp(transform.position, targetPos, posLerp);

            float yawDelta = Mathf.DeltaAngle(transform.eulerAngles.y, targetYaw);
            float newYaw = transform.eulerAngles.y + yawDelta * (1f - Mathf.Exp(-14f * dt));
            transform.rotation = Quaternion.Euler(0f, newYaw, 0f);

            // Crouch blend: sink + squash.
            float crouchTarget = targetCrouch ? 1f : 0f;
            currentCrouchBlend = Mathf.Lerp(currentCrouchBlend, crouchTarget, 1f - Mathf.Exp(-10f * dt));
            float squash = 1f - 0.34f * currentCrouchBlend;
            transform.localScale = new Vector3(1f, squash, 1f);

            // Walk cycle from network speed.
            float spd = targetSpeed;
            if (spd > 0.3f) walkCycle += dt * spd * 1.9f;
            float swing = Mathf.Sin(walkCycle) * Mathf.Clamp01(spd / 4f) * 0.75f;
            float swingSmall = Mathf.Cos(walkCycle) * Mathf.Clamp01(spd / 4f) * 0.08f;
            if (armL != null) armL.localRotation = Quaternion.Euler(swing, 0f, (1f - currentCrouchBlend) * 0.08f);
            if (armR != null) armR.localRotation = Quaternion.Euler(-swing, 0f, -(1f - currentCrouchBlend) * 0.08f);
            if (legL != null) legL.localRotation = Quaternion.Euler(-swing * 0.9f, 0f, 0f);
            if (legR != null) legR.localRotation = Quaternion.Euler(swing * 0.9f, 0f, 0f);

            // Body bob + slight forward lean while moving / crouch sneaking.
            float bob = Mathf.Abs(Mathf.Sin(walkCycle)) * 0.045f * Mathf.Clamp01(spd / 4f);
            if (bodyPart != null)
            {
                Vector3 p = bodyPart.localPosition;
                p.y = 1.08f + bob;
                bodyPart.localPosition = p;
            }
            if (headPart != null)
            {
                headPart.localRotation = Quaternion.Euler(Mathf.Clamp(targetPitch, -40f, 40f) * 0.35f, 0f, 0f);
            }

            // Downed pose: fall over smoothly.
            if (down)
            {
                Quaternion downRot = Quaternion.Euler(-88f, transform.eulerAngles.y, 0f);
                transform.rotation = Quaternion.Slerp(transform.rotation, downRot, 1f - Mathf.Exp(-5f * dt));
            }

            UpdateVisibility();
        }
    }
}
