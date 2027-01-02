using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace GrannyMP
{
    /// <summary>
    /// Reconciles the physical world between players: pick-up items (keys,
    /// hammer, crossbow, shotgun parts, battery, melon...), doors (their
    /// Animation state) and Granny's bear traps.
    ///
    /// The decompiled PickUp script is a 12,000-line single-player monolith, so
    /// instead of rewriting it we SYNC ITS WORLD: at scene load we reflect over
    /// PickUp / resetDay component fields and register every object they touch,
    /// keyed by hierarchy path ("Holder/Key/SafeKey"). Every 100 ms we compare
    /// transforms/active flags and broadcast only the changes; the host relays
    /// them to everyone (star topology) and sends a full snapshot to joiners.
    /// Held items follow their holder automatically because their world
    /// transform keeps changing while carried.
    ///
    /// Rules that keep this stable:
    ///  - Never apply a remote update to an object that is currently a
    ///    descendant of MY player (I am holding/using it locally).
    ///  - Never apply a remote update to objects under the local Player/Granny
    ///    hierarchies or Unity UI (RectTransform) — those are local-only props.
    /// </summary>
    public class MpWorldSync : MonoBehaviour
    {
        private class Entry
        {
            public string Key;
            public Transform T;
            public Animation Anim;
            public bool LastActive;
            public Vector3 LastPos;
            public Quaternion LastRot;
            public string LastClip;
            public float LastAnimTime;
            public bool IsTrap;
            public bool SentDestroy;
        }

        private NetManager net;
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private readonly List<Entry> entryList = new List<Entry>();
        private Transform localPlayerRoot;
        private Transform grannyRoot;
        private GameObject trapPrefab;
        private int trapCounter;
        private float pollTimer;
        private float trapTimer;
        private bool applyingSnapshot;
        private float lastNoiseSentAt = -100f;
        private Vector3 lastNoisePos;
        private float lastDropSentAt = -100f;

        public void AttachToScene(NetManager manager)
        {
            net = manager;
            entries.Clear();
            entryList.Clear();
            trapCounter = 0;
            applyingSnapshot = false;

            GameObject player = GameObject.Find("Player");
            localPlayerRoot = player != null ? player.transform : null;
            EnemyAIGranny granny = FindObjectOfType<EnemyAIGranny>();
            grannyRoot = granny != null ? granny.transform : null;
            if (granny != null) trapPrefab = granny.bearTrap;

            BuildRegistry();
        }

        private void BuildRegistry()
        {
            // 1) Everything PickUp touches (items, locks, placed props).
            PickUp[] pickups = FindObjectsOfType<PickUp>();
            foreach (PickUp pu in pickups) RegisterFieldsOf(pu);

            // 2) Doors closed by resetDay — register them (and their Animation).
            resetDay[] resets = FindObjectsOfType<resetDay>();
            foreach (resetDay rd in resets) RegisterFieldsOf(rd);

            // 3) Any other door-like animated objects in the scene.
            Animation[] anims = FindObjectsOfType<Animation>();
            foreach (Animation a in anims)
            {
                Transform t = a.transform;
                if (!IsDoorLike(t)) continue;
                RegisterTransform(t, true);
            }
        }

        private void RegisterFieldsOf(object component)
        {
            if (component == null) return;
            FieldInfo[] fields = component.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance);
            foreach (FieldInfo f in fields)
            {
                object v = null;
                try { v = f.GetValue(component); } catch (System.Exception) { }
                if (v == null) continue;
                GameObject go = v as GameObject;
                if (go == null)
                {
                    Transform tr = v as Transform;
                    if (tr != null) go = tr.gameObject;
                }
                if (go == null) continue;
                RegisterTransform(go.transform, false);
            }
        }

        private bool IsDoorLike(Transform t)
        {
            if (t == null) return false;
            string pathName = t.name;
            if (pathName.IndexOf("Door", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                pathName.IndexOf("Garde", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                pathName.IndexOf("Loda", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                pathName.IndexOf("Kyl", System.StringComparison.OrdinalIgnoreCase) < 0 &&
                pathName.IndexOf("Vitrin", System.StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            return true;
        }

        private void RegisterTransform(Transform t, bool forceDoorAnim)
        {
            if (t == null) return;
            if (localPlayerRoot != null && (t == localPlayerRoot || t.IsChildOf(localPlayerRoot))) return;
            if (grannyRoot != null && (t == grannyRoot || t.IsChildOf(grannyRoot))) return;
            if (t is RectTransform) return;

            // Skip UI subtrees.
            Transform cursor = t;
            while (cursor != null)
            {
                if (cursor.GetComponent<Canvas>() != null) return;
                cursor = cursor.parent;
            }

            string key = MpPath.Build(t);
            if (entries.ContainsKey(key)) return;

            Entry e = new Entry();
            e.Key = key;
            e.T = t;
            e.LastActive = t.gameObject.activeSelf;
            e.LastPos = t.position;
            e.LastRot = t.rotation;
            e.Anim = t.GetComponent<Animation>();
            entries[key] = e;
            entryList.Add(e);
        }

        public void RegisterTrap(Transform t, string forcedKey)
        {
            if (t == null) return;
            string key = forcedKey != null ? forcedKey : MpPath.Build(t);
            if (entries.ContainsKey(key)) return;
            Entry e = new Entry();
            e.Key = key;
            e.T = t;
            e.LastActive = true;
            e.LastPos = t.position;
            e.LastRot = t.rotation;
            e.IsTrap = true;
            entries[key] = e;
            entryList.Add(e);
        }

        // ---------------------------------------------------------------- polling / sending

        private void Update()
        {
            if (net == null || !net.Connected || !net.IsInGameScene) return;

            pollTimer -= Time.deltaTime;
            if (pollTimer <= 0f)
            {
                pollTimer = 0.1f;
                PollEntries();
            }

            trapTimer -= Time.deltaTime;
            if (trapTimer <= 0f)
            {
                trapTimer = 1f;
                PollTraps();
            }
        }

        private void PollEntries()
        {
            if (applyingSnapshot) return;

            // Detect destroyed traps (picked up / day reset) on MY machine.
            for (int i = entryList.Count - 1; i >= 0; i--)
            {
                Entry e = entryList[i];
                if (e.T == null)
                {
                    if (e.IsTrap && !e.SentDestroy)
                    {
                        e.SentDestroy = true;
                        string msg = MpMsg.Join("TRAPDEL", e.Key);
                        if (net.IsHost) net.Broadcast(msg);
                        else net.SendToHost(msg);
                    }
                    entries.Remove(e.Key);
                    entryList.RemoveAt(i);
                }
            }

            foreach (Entry e in entryList)
            {
                Transform t = e.T;
                if (t == null) continue;
                bool active = t.gameObject.activeSelf;
                bool changed = false;
                if (active != e.LastActive) changed = true;
                if ((t.position - e.LastPos).sqrMagnitude > 0.0004f) changed = true;
                if (Quaternion.Angle(t.rotation, e.LastRot) > 0.4f) changed = true;

                string clip = null;
                float animTime = 0f;
                if (e.Anim != null && e.Anim.clip != null && e.Anim.IsPlaying(e.Anim.clip.name))
                {
                    clip = e.Anim.clip.name;
                    try { animTime = e.Anim[clip].time; } catch (System.Exception) { }
                    if (clip != e.LastClip || Mathf.Abs(animTime - e.LastAnimTime) > 0.45f)
                    {
                        // Door animation state changed: sync it as a DOOR event.
                        if (net.IsHost) net.Broadcast(MpMsg.Join("DOOR", e.Key, clip, MpMsg.F(animTime)));
                        else net.SendToHost(MpMsg.Join("DOOR", e.Key, clip, MpMsg.F(animTime)));
                        e.LastClip = clip;
                        e.LastAnimTime = animTime;
                    }
                }

                if (!changed) continue;

                e.LastActive = active;
                e.LastPos = t.position;
                e.LastRot = t.rotation;

                string msg = MpMsg.Join("ITEM", e.Key, active ? "1" : "0",
                    MpMsg.F(t.position.x), MpMsg.F(t.position.y), MpMsg.F(t.position.z),
                    MpMsg.F(t.rotation.x), MpMsg.F(t.rotation.y), MpMsg.F(t.rotation.z), MpMsg.F(t.rotation.w));
                if (net.IsHost) net.Broadcast(msg);
                else net.SendToHost(msg);

                // Dropped-item sound for Granny: throttle noise reports to 1 per 1.5s.
                if (net.IsClient)
                {
                    if (Time.time - lastDropSentAt > 1.5f && t.position.y > e.LastPos.y - 3f)
                    {
                        // only when this object recently fell near us would be ideal;
                        // cheap version: report our own drops via PickUp poll below.
                    }
                }
            }

            ReportLocalDropNoise();
        }

        private void ReportLocalDropNoise()
        {
            if (net == null || !net.IsInGameScene) return;
            PickUp pu = net.LocalPickUp;
            if (pu == null) return;
            // dropObjectButton becomes active while holding something; when it
            // flips off (and we recently had it on), we probably dropped/threw.
            _dropButtonWasActive = _dropButtonWasActive; // no-op, state kept below
            bool activeNow = pu.dropObjectButton != null && pu.dropObjectButton.activeSelf;
            if (_dropButtonWasActive && !activeNow && Time.time - lastDropSentAt > 2f && Time.time - lastNoiseSentAt > 0f)
            {
                lastDropSentAt = Time.time;
                Vector3 p = net.LocalPlayerObj != null ? net.LocalPlayerObj.transform.position : Vector3.zero;
                net.ReportNoise(p, 2);
            }
            _dropButtonWasActive = activeNow;

            // Running feet make noise every ~2.5s.
            CharacterController cc = net.LocalPlayerObj != null ? net.LocalPlayerObj.GetComponent<CharacterController>() : null;
            bool crouching = false;
            playerCrawl crawl = FindObjectOfType<playerCrawl>();
            if (crawl != null) crouching = crawl.PlayerHukarSig;
            if (cc != null && cc.velocity.magnitude > 5.8f && !crouching && Time.time - lastNoiseSentAt > 2.5f)
            {
                lastNoiseSentAt = Time.time;
                net.ReportNoise(net.LocalPlayerObj.transform.position, 1);
            }
        }

        private bool _dropButtonWasActive;

        private void PollTraps()
        {
            if (applyingSnapshot) return;
            GameObject[] traps = GameObject.FindGameObjectsWithTag("BearTrapActivated");
            foreach (GameObject trap in traps)
            {
                string path = MpPath.Build(trap.transform);
                bool known = false;
                foreach (Entry e in entryList)
                {
                    if (e.IsTrap && e.T == trap.transform) { known = true; break; }
                }
                if (known) continue;
                string key = "MPTrap_" + (++trapCounter);
                // Rename the host copy so everyone shares one stable name.
                trap.name = key;
                RegisterTrap(trap.transform, key);
                string msg = MpMsg.Join("TRAP", key,
                    MpMsg.F(trap.transform.position.x), MpMsg.F(trap.transform.position.y), MpMsg.F(trap.transform.position.z),
                    MpMsg.F(trap.transform.rotation.x), MpMsg.F(trap.transform.rotation.y), MpMsg.F(trap.transform.rotation.z), MpMsg.F(trap.transform.rotation.w));
                if (net.IsHost) net.Broadcast(msg);
                else net.SendToHost(msg);
            }
        }

        // ---------------------------------------------------------------- snapshot

        public IEnumerator SendSnapshotDelayed(NetConnection conn, float delay)
        {
            yield return new WaitForSeconds(delay);
            SendSnapshotTo(conn);
        }

        public void BroadcastSnapshot()
        {
            if (net == null || !net.IsHost) return;
            net.Broadcast(MpMsg.Join("SNAPBEGIN", entryList.Count.ToString()));
            foreach (Entry e in entryList)
            {
                if (e.T == null) continue;
                net.Broadcast(MpMsg.Join("ITEM", e.Key, e.T.gameObject.activeSelf ? "1" : "0",
                    MpMsg.F(e.T.position.x), MpMsg.F(e.T.position.y), MpMsg.F(e.T.position.z),
                    MpMsg.F(e.T.rotation.x), MpMsg.F(e.T.rotation.y), MpMsg.F(e.T.rotation.z), MpMsg.F(e.T.rotation.w)));
            }
            net.Broadcast(MpMsg.Join("SNAPEND"));
        }

        public void SendSnapshotTo(NetConnection conn)
        {
            if (net == null || !net.IsHost || conn == null) return;
            conn.SendLine(MpMsg.Join("SNAPBEGIN", entryList.Count.ToString()));
            foreach (Entry e in entryList)
            {
                if (e.T == null) continue;
                conn.SendLine(MpMsg.Join("ITEM", e.Key, e.T.gameObject.activeSelf ? "1" : "0",
                    MpMsg.F(e.T.position.x), MpMsg.F(e.T.position.y), MpMsg.F(e.T.position.z),
                    MpMsg.F(e.T.rotation.x), MpMsg.F(e.T.rotation.y), MpMsg.F(e.T.rotation.z), MpMsg.F(e.T.rotation.w)));
            }
            conn.SendLine(MpMsg.Join("SNAPEND"));
        }

        /// <summary>Client: push my full current world state to the host (after a RESYNC).</summary>
        public void SendAllToHost()
        {
            if (net == null || !net.IsClient) return;
            foreach (Entry e in entryList)
            {
                if (e.T == null) continue;
                Transform tr = e.T;
                net.SendToHost(MpMsg.Join("ITEM", e.Key, tr.gameObject.activeSelf ? "1" : "0",
                    MpMsg.F(tr.position.x), MpMsg.F(tr.position.y), MpMsg.F(tr.position.z),
                    MpMsg.F(tr.rotation.x), MpMsg.F(tr.rotation.y), MpMsg.F(tr.rotation.z), MpMsg.F(tr.rotation.w)));
            }
        }

        // ---------------------------------------------------------------- receiving

        public void OnHostRelay(string[] p, int fromId, NetConnection fromConn)
        {
            // Apply to the host copy first, then relay to the other clients.
            ApplyItemOrDoor(p, true);
            net.Broadcast(string.Join("|", p), fromConn);
        }

        public void ApplyRemote(string[] p)
        {
            if (p.Length == 0) return;
            string type = p[0];
            if (type == "SNAPBEGIN") { applyingSnapshot = true; return; }
            if (type == "SNAPEND") { applyingSnapshot = false; RefreshEntryCache(); return; }
            ApplyItemOrDoor(p, false);
        }

        private void RefreshEntryCache()
        {
            foreach (Entry e in entryList)
            {
                if (e.T == null) continue;
                e.LastActive = e.T.gameObject.activeSelf;
                e.LastPos = e.T.position;
                e.LastRot = e.T.rotation;
            }
        }

        private void ApplyItemOrDoor(string[] p, bool fromClientToHost)
        {
            string type = p[0];
            if (type == "ITEM" && p.Length >= 10)
            {
                string key = p[1];
                Entry e;
                if (!entries.TryGetValue(key, out e))
                {
                    // Unknown to us (maybe a spawned trap): try to find by path.
                    Transform found = MpPath.Find(key);
                    if (found == null) return;
                    RegisterTransform(found, false);
                    if (!entries.TryGetValue(key, out e)) return;
                }
                Transform t = e.T;
                if (t == null) return;
                // I am holding/using this locally: my version wins.
                if (localPlayerRoot != null && t.IsChildOf(localPlayerRoot)) return;

                float x, y, z, qx, qy, qz, qw;
                if (!MpMsg.TryFloat(p[3], out x) || !MpMsg.TryFloat(p[4], out y) || !MpMsg.TryFloat(p[5], out z)) return;
                if (!MpMsg.TryFloat(p[6], out qx) || !MpMsg.TryFloat(p[7], out qy) || !MpMsg.TryFloat(p[8], out qz) || !MpMsg.TryFloat(p[9], out qw)) return;

                // Detach from any (remote) holder parent so world placement is exact.
                if (t.parent != null && IsHolderParent(t.parent)) t.SetParent(null);

                t.position = new Vector3(x, y, z);
                t.rotation = new Quaternion(qx, qy, qz, qw).normalized;

                Rigidbody rb = t.GetComponent<Rigidbody>();
                if (rb != null && !rb.isKinematic) rb.velocity = Vector3.zero;

                bool active = p[2] == "1";
                if (t.gameObject.activeSelf != active) t.gameObject.SetActive(active);

                e.LastActive = active;
                e.LastPos = t.position;
                e.LastRot = t.rotation;
            }
            else if (type == "DOOR" && p.Length >= 4)
            {
                string key = p[1];
                Entry e;
                if (!entries.TryGetValue(key, out e))
                {
                    Transform found = MpPath.Find(key);
                    if (found == null) return;
                    RegisterTransform(found, true);
                    if (!entries.TryGetValue(key, out e)) return;
                }
                if (e.T == null) return;
                Animation anim = e.Anim != null ? e.Anim : e.T.GetComponent<Animation>();
                if (anim == null) anim = e.T.GetComponentInChildren<Animation>();
                if (anim == null) return;
                string clip = p[2];
                float time;
                if (!MpMsg.TryFloat(p[3], out time)) time = 0f;
                if (anim.GetClip(clip) == null) return;
                anim.Play(clip);
                try { anim[clip].time = time; } catch (System.Exception) { }
                e.Anim = anim;
                e.LastClip = clip;
                e.LastAnimTime = time;
            }
            else if (type == "TRAP" && p.Length >= 9)
            {
                string key = p[1];
                if (entries.ContainsKey(key)) return;
                float x, y, z, qx, qy, qz, qw;
                if (!MpMsg.TryFloat(p[2], out x) || !MpMsg.TryFloat(p[3], out y) || !MpMsg.TryFloat(p[4], out z)) return;
                if (!MpMsg.TryFloat(p[5], out qx) || !MpMsg.TryFloat(p[6], out qy) || !MpMsg.TryFloat(p[7], out qz) || !MpMsg.TryFloat(p[8], out qw)) return;

                GameObject trap = null;
                if (trapPrefab != null)
                {
                    trap = Instantiate(trapPrefab, new Vector3(x, y, z), new Quaternion(qx, qy, qz, qw).normalized);
                }
                else
                {
                    trap = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    trap.transform.position = new Vector3(x, y, z);
                    trap.transform.rotation = new Quaternion(qx, qy, qz, qw).normalized;
                    trap.transform.localScale = new Vector3(0.5f, 0.15f, 0.5f);
                }
                trap.name = key;
                try { trap.tag = "BearTrapActivated"; } catch (System.Exception) { }
                RegisterTrap(trap.transform, key);
            }
            else if (type == "TRAPDEL" && p.Length >= 2)
            {
                string key = p[1];
                Entry e;
                if (entries.TryGetValue(key, out e) && e.T != null)
                {
                    Destroy(e.T.gameObject);
                }
            }
        }

        private bool IsHolderParent(Transform parent)
        {
            // Held items are parented under the holder player's drop points.
            // Remote parents are MPPlayer_* roots or the local Player hierarchy.
            if (parent == null) return false;
            if (localPlayerRoot != null && parent.IsChildOf(localPlayerRoot)) return false; // handled by caller guard
            if (parent.name.StartsWith("MPPlayer_")) return true;
            Transform cursor = parent;
            while (cursor != null)
            {
                if (cursor.name.StartsWith("MPPlayer_")) return true;
                if (cursor.name == "Player") return true;
                cursor = cursor.parent;
            }
            return false;
        }
    }

    /// <summary>Hierarchy path keys ("A/B/C") used as stable world-object ids.</summary>
    public static class MpPath
    {
        public static string Build(Transform t)
        {
            if (t == null) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            Transform cursor = t;
            while (cursor != null)
            {
                if (sb.Length > 0) sb.Insert(0, "/");
                sb.Insert(0, cursor.name);
                cursor = cursor.parent;
            }
            return sb.ToString();
        }

        public static Transform Find(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string[] parts = path.Split('/');
            Transform cursor = null;
            GameObject[] roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
            foreach (GameObject root in roots)
            {
                if (root.name == parts[0]) { cursor = root.transform; break; }
            }
            if (cursor == null)
            {
                GameObject byName = GameObject.Find(parts[parts.Length - 1]);
                return byName != null ? byName.transform : null;
            }
            for (int i = 1; i < parts.Length; i++)
            {
                Transform next = null;
                foreach (Transform child in cursor)
                {
                    if (child.name == parts[i]) { next = child; break; }
                }
                if (next == null) return null;
                cursor = next;
            }
            return cursor;
        }
    }
}
