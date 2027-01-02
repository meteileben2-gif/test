using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace GrannyMP
{
    /// <summary>
    /// HOST ONLY. Makes the original single-player Granny AI work in co-op:
    ///
    ///  - EnemyEye (patched) reports WHICH player she can see (seenTarget).
    ///  - This director points EnemyAIGranny.player / .playerPos at that player
    ///    (or at whoever made noise, or the nearest teammate when idle), so the
    ///    original chase / search / door-opening code hunts the whole party.
    ///  - Remote players' hiding spots (bed/coffin/car/closet) are applied to
    ///    the original global flags while they are the current target.
    ///  - When she catches a REMOTE player, the original Playercaught()
    ///    coroutine is short-circuited (patched guard in EnemyAIGranny) and
    ///    this director tells that client "CAUGHTYOU" and puts Granny into a
    ///    short search cooldown — she never teleports the host player for
    ///    somebody else's catch.
    ///  - Noise events from clients (running, drops, shots) are fed into the
    ///    original hearing system via a "TempNav(Clone)" marker, exactly like
    ///    the single-player GrannyHear trigger does.
    /// </summary>
    public class MpGrannyDirector : MonoBehaviour
    {
        private NetManager net;
        private EnemyAIGranny granny;
        private EnemyEye grannyEye;
        private Transform tempNavMarker;
        private float targetTimer;
        private float spiderTimer;

        public int CurrentTargetId;
        public bool CurrentTargetIsRemote;
        private int lastSeenId;
        private float lastSeenAt = -100f;

        private bool hasNoise;
        private Vector3 noisePos;
        private int noiseOwnerId;
        private float noiseAt = -100f;

        private readonly Dictionary<int, float> invulnerableUntil = new Dictionary<int, float>();
        private bool cooldownRunning;

        public void AttachToScene(NetManager manager)
        {
            net = manager;
            granny = FindObjectOfType<EnemyAIGranny>();
            EnemyEye[] eyes = FindObjectsOfType<EnemyEye>();
            grannyEye = eyes.Length > 0 ? eyes[0] : null;
            if (tempNavMarker == null)
            {
                tempNavMarker = new GameObject("TempNav(Clone)");
                tempNavMarker.hideFlags = HideFlags.HideInHierarchy;
            }
            SceneManagerMoveMarker();
            RefreshTargets();
        }

        private void SceneManagerMoveMarker()
        {
            if (tempNavMarker != null)
            {
                try { UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(tempNavMarker, UnityEngine.SceneManagement.SceneManager.GetActiveScene()); }
                catch (System.Exception) { }
            }
        }

        public void RefreshTargets()
        {
            if (grannyEye == null) return;
            List<Transform> targets = new List<Transform>();
            foreach (MpPlayerInfo info in net.Players.Values)
            {
                if (info.IsLocal) continue;
                if (info.Model != null && info.Model.gameObject.activeInHierarchy)
                    targets.Add(info.Model.transform);
            }
            grannyEye.extraTargets = targets.ToArray();
        }

        private int ResolveId(Transform t)
        {
            if (t == null || net == null) return 0;
            // Local player GameObject / camera?
            if (net.LocalPlayerObj != null)
            {
                if (t == net.LocalPlayerObj.transform) return net.LocalId;
                if (t.IsChildOf(net.LocalPlayerObj.transform)) return net.LocalId;
            }
            foreach (MpPlayerInfo info in net.Players.Values)
            {
                if (info.Model == null) continue;
                if (t == info.Model.transform) return info.Id;
                if (t.IsChildOf(info.Model.transform)) return info.Id;
            }
            // Fallback by name MPPlayer_<id>
            string n = t.name;
            const string prefix = "MPPlayer_";
            if (n.StartsWith(prefix))
            {
                int id;
                string rest = n.Substring(prefix.Length);
                int us = rest.IndexOf('_');
                if (us >= 0) rest = rest.Substring(0, us);
                if (int.TryParse(rest, out id)) return id;
            }
            return 0;
        }

        private bool IsRemoteId(int id)
        {
            if (id == 0 || net == null) return false;
            MpPlayerInfo info;
            return net.Players.TryGetValue(id, out info) && !info.IsLocal;
        }

        private void Update()
        {
            if (net == null || !net.IsHost || !net.IsInGameScene) return;
            if (granny == null) { AttachToScene(net); if (granny == null) return; }

            targetTimer -= Time.deltaTime;
            if (targetTimer <= 0f)
            {
                targetTimer = 0.15f;
                RefreshTargets();
                RetargetGranny();
            }

            // If the original AI just started a catch on a REMOTE target, the
            // patched Playercaught() guard normally handles it first. This is
            // the belt-and-braces path (order of Updates is not guaranteed).
            if (granny.playerGetCaught && CurrentTargetIsRemote && !cooldownRunning)
            {
                OnRemoteCaughtByGranny();
            }

            spiderTimer -= Time.deltaTime;
            if (spiderTimer <= 0f)
            {
                spiderTimer = 0.25f;
                CheckSpiderBites();
            }
        }

        private void RetargetGranny()
        {
            // 1) Someone is visibly seen right now (EnemyEye.seenTarget).
            int seenId = 0;
            if (granny.seenTarget != null)
            {
                seenId = ResolveId(granny.seenTarget);
                if (seenId != 0 && net.IsPlayerAliveTargetable(seenId) && !IsInvulnerable(seenId))
                {
                    lastSeenId = seenId;
                    lastSeenAt = Time.time;
                }
                else seenId = 0;
            }

            // 2) Recent noise (running feet, dropped items, shots).
            int focusId = seenId;
            Vector3 noiseFocus = noisePos;
            bool noiseFresh = hasNoise && Time.time - noiseAt < 6f && net.IsPlayerAliveTargetable(noiseOwnerId);
            if (focusId == 0 && noiseFresh) focusId = noiseOwnerId;

            // 3) While hunting, keep hunting the last seen player.
            if (focusId == 0 && (granny.huntPlayer || granny.grannyIsFollow) && Time.time - lastSeenAt < 8f && net.IsPlayerAliveTargetable(lastSeenId))
                focusId = lastSeenId;

            // Cooldown after a catch: Granny stands/searches, don't retarget.
            if (cooldownRunning) return;

            // 4) Idle: point the distance/near checks at the nearest alive player.
            if (focusId == 0)
            {
                float best = float.MaxValue;
                foreach (MpPlayerInfo info in net.Players.Values)
                {
                    if (!net.IsPlayerAliveTargetable(info.Id)) continue;
                    Transform t = net.GetPlayerTransform(info.Id);
                    if (t == null) continue;
                    float d = Vector3.Distance(t.position, granny.transform.position);
                    if (d < best) { best = d; focusId = info.Id; }
                }
            }

            if (focusId == 0) return;

            MpPlayerInfo focus;
            if (!net.Players.TryGetValue(focusId, out focus)) return;
            Transform rootT = net.GetPlayerTransform(focusId);
            Transform eyeT = net.GetPlayerEyeTransform(focusId);
            if (rootT == null) return;

            bool changed = focusId != CurrentTargetId;
            CurrentTargetId = focusId;
            CurrentTargetIsRemote = !focus.IsLocal;

            // Point the original AI at the focus player.
            granny.player = rootT;
            if (eyeT != null) granny.playerPos = eyeT;

            if (CurrentTargetIsRemote)
            {
                ApplyRemoteHiding(focus);
                // Catch check (original AI also does this when seenTarget is
                // the focus; doing it here too covers the eye-proxy case).
                if (seenId == focusId && !cooldownRunning)
                {
                    Vector3 eyePos = eyeT != null ? eyeT.position : rootT.position;
                    Vector3 grannyEyePos = granny.grannyEye != null ? granny.grannyEye.position : granny.transform.position;
                    float dist = Vector3.Distance(eyePos, grannyEyePos);
                    bool protectedByHiding = focus.HideMode == 4 || focus.HideMode == 5 || focus.HideMode == 6;
                    if (dist < granny.attackDistance && !protectedByHiding && !IsInvulnerable(focusId)
                        && !granny.hitByArrow && !granny.hitByGun && !granny.bastuKilled && !granny.hitByCar)
                    {
                        OnRemoteCaught(focusId, "granny");
                        return;
                    }
                }
            }
            else
            {
                ClearRemoteHiding();
            }

            if (changed && noiseFresh && focusId == noiseOwnerId)
            {
                // Feed the original hearing system.
                if (tempNavMarker != null) tempNavMarker.position = noiseFocus;
                granny.grannyHearPlayer = true;
                granny.startTimerSearch = false;
                granny.GrannySearching = false;
            }
        }

        private void ApplyRemoteHiding(MpPlayerInfo focus)
        {
            // Only while Granny is following/hunting this player do the
            // original bed/coffin/car checks use these flags against playerPos.
            granny.playerHidingUnderBed = focus.HideMode >= 1 && focus.HideMode <= 3;
            granny.hidingUnderBed1 = focus.HideMode == 1;
            granny.hidingUnderBed2 = focus.HideMode == 2;
            granny.hidingUnderBed3 = focus.HideMode == 3;
            granny.playerHidingInCoffin = focus.HideMode == 4;
            granny.hidingInCoffin4 = focus.HideMode == 4;
            granny.playerHidingInCoffinBackyard = focus.HideMode == 5;
            granny.hidingInCoffinBY = focus.HideMode == 5;
            granny.playerHidingInCar = focus.HideMode == 6;
            granny.hidingInCar = focus.HideMode == 6;
            granny.playerHiding = focus.HideMode == 7;
        }

        private void ClearRemoteHiding()
        {
            // The host-local systems (bed buttons etc.) drive these for the
            // local player; just make sure a previous remote target stops driving them.
            if (CurrentTargetIsRemote) return;
            // (nothing: local scripts own these flags now)
        }

        public void OnNoise(int playerId, Vector3 pos, int kind)
        {
            if (granny == null) return;
            hasNoise = true;
            noisePos = pos;
            noiseOwnerId = playerId;
            noiseAt = Time.time;

            if (kind == 4) { OnRemoteStun(playerId, "gun"); return; }
            if (kind == 5) { OnRemoteStun(playerId, "arrow"); return; }

            if (tempNavMarker != null) tempNavMarker.position = pos;
            // Running feet / drops / throws: she goes to investigate.
            if (kind == 1 || kind == 2 || kind == 3)
            {
                granny.grannyHearPlayer = true;
                granny.startTimerSearch = false;
                if (!granny.seePlayer) granny.GrannySearching = false;
            }
        }

        public void OnRemoteStun(int playerId, string what)
        {
            if (granny == null) return;
            if (what == "gun") granny.hitByGun = true;
            else if (what == "arrow") granny.hitByArrow = true;
            // Tiny behaviour bonus: a stunned Granny drops her current target.
            granny.huntPlayer = false;
            granny.grannyIsFollow = false;
        }

        private bool IsInvulnerable(int playerId)
        {
            float until;
            return invulnerableUntil.TryGetValue(playerId, out until) && Time.time < until;
        }

        public void OnRemoteCaughtByGranny()
        {
            if (CurrentTargetIsRemote) OnRemoteCaught(CurrentTargetId, "granny");
        }

        public void OnRemoteCaught(int playerId, string reason)
        {
            if (granny == null || cooldownRunning) return;
            MpPlayerInfo info;
            if (!net.Players.TryGetValue(playerId, out info) || info.IsLocal) return;

            net.SendToPlayer(playerId, MpMsg.Join("CAUGHTYOU", playerId.ToString(), reason));
            net.RegisterCaught(playerId, reason, false);
            invulnerableUntil[playerId] = Time.time + 6f;

            // Reset Granny's catch state so the original Playercaught() flow
            // (patched) and the next Update don't re-trigger or teleport the
            // host player. She goes into search mode nearby.
            granny.playerGetCaught = false;
            granny.attackingPlayer = false;
            granny.huntPlayer = false;
            granny.grannyIsFollow = false;
            granny.seePlayer = false;
            granny.seenTarget = null;
            lastSeenId = 0;
            StartCoroutine(CatchCooldown());
        }

        public void OnAnyPlayerCaught(int playerId)
        {
            invulnerableUntil[playerId] = Time.time + 6f;
            MpPlayerInfo info;
            if (net.Players.TryGetValue(playerId, out info) && info.IsLocal)
            {
                // Host player caught legitimately: original flow already ran
                // Playercaught(); just make Granny lose interest gracefully.
                granny.playerGetCaught = false;
                granny.attackingPlayer = false;
                granny.huntPlayer = false;
                granny.grannyIsFollow = false;
                StartCoroutine(CatchCooldown());
            }
        }

        private IEnumerator CatchCooldown()
        {
            cooldownRunning = true;
            if (granny != null && granny.navComponent != null) granny.navComponent.speed = 0f;
            granny.startTimerSearch = true;
            granny.GrannySearching = true;
            yield return new WaitForSeconds(1.6f);
            if (granny != null)
            {
                if (granny.navComponent != null) granny.navComponent.speed = granny.grannysVarSpeed;
                hasNoise = false;
            }
            cooldownRunning = false;
        }

        private void CheckSpiderBites()
        {
            // Spider AI itself is host-simulated only toward the host player
            // (its decompiled script targets a single player). As a co-op
            // bonus, if the host spider touches a remote proxy, that player
            // gets caught just like in single-player.
            GameObject spider = GameObject.Find("Spider");
            if (spider == null || !spider.activeSelf) return;
            foreach (MpPlayerInfo info in net.Players.Values)
            {
                if (info.IsLocal || info.Spectator || info.CaughtToday) continue;
                if (info.Model == null) continue;
                if (IsInvulnerable(info.Id)) continue;
                if (Vector3.Distance(info.Pos, spider.transform.position) < 1.4f)
                {
                    net.SendToPlayer(info.Id, MpMsg.Join("CAUGHTYOU", info.Id.ToString(), "spider"));
                    net.RegisterCaught(info.Id, "spider", false);
                    invulnerableUntil[info.Id] = Time.time + 6f;
                }
            }
        }
    }
}
